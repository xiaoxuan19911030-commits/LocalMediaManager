#!/bin/sh
set -eu

TOKEN_DIR=/run/localmediamanager
TOKEN_FILE="$TOKEN_DIR/bridge-token"
mkdir -p "$TOKEN_DIR"

refuse() {
  echo "LMM data-safety: $1; refusing startup so no new empty library is created." >&2
  echo "Fix the /data mount (or restore the expected data directory) and restart." >&2
  exit 78
}

# --- Data identity protection -------------------------------------------
# /data carries a random identity written the first time this data directory
# is used. A copy is kept in the package run directory
# (${TRIM_PKGVAR}/run -> /run/localmediamanager). On every start both must
# agree. This catches a Server that was (re)created against a different or
# empty directory, which previously led to a silent new empty library.
#
#   database | /data id | run id | action
#   missing  | -        | set    | refuse  (installed instance, wrong/empty /data)
#   missing  | -        | none   | first install: create identity, initialize
#   present  | set      | set    | refuse if different
#   present  | none     | set    | refuse  (different, unmarked database)
#   present  | set      | none   | adopt   (run directory was reset)
#   present  | none     | none   | adopt   (first start after this protection)
#
# Intentional data moves/restores into a NEW directory require deleting the
# run identity file deliberately; normal in-place backup restore keeps /data
# and therefore its identity.
DATA_ROOT="${LMM_DATA_ROOT:-/data}"
DATABASE_PATH="${LMM_DATABASE_PATH:-$DATA_ROOT/data/LocalMediaManager.db}"
BACKUP_ROOT="$(dirname "$DATABASE_PATH")/backups"
DATA_ID_FILE="$DATA_ROOT/.lmm-data-identity"
RUN_ID_FILE="$TOKEN_DIR/data-identity"

read_id() {
  if [ -s "$1" ]; then tr -dc 'a-f0-9-' < "$1" | head -c 64; fi
}
write_id() {
  umask 077
  printf '%s\n' "$2" > "$1.tmp.$$"
  mv -f "$1.tmp.$$" "$1"
}
new_id() {
  if [ -r /proc/sys/kernel/random/uuid ]; then cat /proc/sys/kernel/random/uuid
  else od -An -N16 -tx1 /dev/urandom | tr -d ' \n'; fi
}

data_id="$(read_id "$DATA_ID_FILE")"
run_id="$(read_id "$RUN_ID_FILE")"

if [ ! -f "$DATABASE_PATH" ]; then
  # A missing database next to existing backups means the wrong or incomplete
  # data volume is mounted (kept from the previous protection).
  if find "$BACKUP_ROOT" -type f \( -name 'lmm-backup-*.zip' -o -name 'LocalMediaManager.db' \) -print -quit 2>/dev/null | grep -q .; then
    refuse "persistent database is missing while backups exist"
  fi
  if [ -n "$run_id" ]; then
    refuse "this installation already owns data identity $run_id but /data has no database"
  fi
  identity="${data_id:-$(new_id)}"
  mkdir -p "$DATA_ROOT"
  write_id "$DATA_ID_FILE" "$identity"
  write_id "$RUN_ID_FILE" "$identity"
else
  if [ -n "$run_id" ] && [ -n "$data_id" ] && [ "$run_id" != "$data_id" ]; then
    refuse "/data identity $data_id does not match this installation ($run_id)"
  fi
  if [ -n "$run_id" ] && [ -z "$data_id" ]; then
    refuse "/data contains an unmarked database that is not this installation's data ($run_id)"
  fi
  identity="${data_id:-${run_id:-$(new_id)}}"
  [ -n "$data_id" ] || write_id "$DATA_ID_FILE" "$identity"
  [ -n "$run_id" ] || write_id "$RUN_ID_FILE" "$identity"
fi
echo "LMM data identity verified: $identity"
# -------------------------------------------------------------------------

if [ ! -s "$TOKEN_FILE" ]; then
  umask 077
  TOKEN_TMP="$TOKEN_FILE.tmp.$$"
  od -An -N32 -tx1 /dev/urandom | tr -d ' \n' > "$TOKEN_TMP"
  chmod 600 "$TOKEN_TMP"
  mv -f "$TOKEN_TMP" "$TOKEN_FILE"
fi
LMM_BRIDGE_TOKEN=$(cat "$TOKEN_FILE")
if [ -z "$LMM_BRIDGE_TOKEN" ]; then
  echo "Bridge token initialization failed" >&2
  exit 1
fi
export LMM_BRIDGE_TOKEN
exec /entrypoint.sh
