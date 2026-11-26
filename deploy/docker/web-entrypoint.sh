#!/bin/sh
set -eu

TOKEN_FILE="${LMM_BRIDGE_TOKEN_FILE:-/run/localmediamanager/bridge-token}"
attempt=0
while [ ! -s "$TOKEN_FILE" ] && [ "$attempt" -lt 300 ]; do
  attempt=$((attempt + 1))
  sleep 0.2 2>/dev/null || sleep 1
done
if [ ! -s "$TOKEN_FILE" ]; then
  echo "Bridge token was not created by the Server at $TOKEN_FILE" >&2
  exit 1
fi
LMM_BRIDGE_TOKEN=$(cat "$TOKEN_FILE")
export LMM_BRIDGE_TOKEN
exec /docker-entrypoint.sh nginx -g 'daemon off;'
