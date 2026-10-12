#!/bin/sh
set -eu

if [ "${LMM_EDGE_ALLOW_HTTP_TEST:-}" != "1" ]; then
  certificate_path="${LMM_EDGE_CERTIFICATE_PATH:-/certs/edge.crt}"
  certificate_key_path="${LMM_EDGE_CERTIFICATE_KEY_PATH:-/certs/edge.key}"
  if [ ! -s "$certificate_path" ] || [ ! -s "$certificate_key_path" ]; then
    umask 077
    mkdir -p "$(dirname "$certificate_path")" "$(dirname "$certificate_key_path")"
    openssl req -x509 -newkey rsa:2048 -nodes -sha256 -days 30 \
      -subj "/CN=localmediamanager-remote-edge" \
      -addext "subjectAltName=DNS:localmediamanager-remote-edge" \
      -keyout "$certificate_key_path" -out "$certificate_path" >/dev/null 2>&1
  fi
fi

exec dotnet LocalMediaManager.RemoteEdge.dll
