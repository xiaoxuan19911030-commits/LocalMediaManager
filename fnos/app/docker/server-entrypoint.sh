#!/bin/sh
set -eu

TOKEN_DIR=/run/localmediamanager
TOKEN_FILE="$TOKEN_DIR/bridge-token"
mkdir -p "$TOKEN_DIR"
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
