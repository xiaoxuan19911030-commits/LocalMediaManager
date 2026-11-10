#!/bin/sh
set -eu

if [ "${LMM_EDGE_ALLOW_HTTP_TEST:-}" != "1" ]; then
  certificate_path="${LMM_EDGE_CERTIFICATE_PATH:-/certs/edge.crt}"
  certificate_key_path="${LMM_EDGE_CERTIFICATE_KEY_PATH:-/certs/edge.key}"
  if [ ! -s "$certificate_path" ] || [ ! -s "$certificate_key_path" ]; then
    umask 077
    mkdir -p "$(dirname "$certificate_path")" "$(dirname "$certificate_key_path")"
    certificate_names="${LMM_EDGE_CERTIFICATE_HOSTNAMES:-localmediamanager-remote-edge}"
    san_entries=""
    old_ifs="$IFS"
    IFS=','
    for certificate_name in $certificate_names; do
      certificate_name=$(printf '%s' "$certificate_name" | tr -d '[:space:]')
      [ -n "$certificate_name" ] || continue
      case "$certificate_name" in
        *:* ) san_entry="IP:${certificate_name}" ;;
        *[!0-9.]* ) san_entry="DNS:${certificate_name}" ;;
        * ) san_entry="IP:${certificate_name}" ;;
      esac
      if [ -n "$san_entries" ]; then san_entries="${san_entries},${san_entry}"; else san_entries="$san_entry"; fi
    done
    IFS="$old_ifs"
    [ -n "$san_entries" ] || san_entries="DNS:localmediamanager-remote-edge"
    openssl req -x509 -newkey rsa:2048 -nodes -sha256 -days 30 \
      -subj "/CN=localmediamanager-remote-edge" \
      -addext "subjectAltName=${san_entries}" \
      -keyout "$certificate_key_path" -out "$certificate_path" >/dev/null 2>&1
  fi
fi

exec dotnet LocalMediaManager.RemoteEdge.dll
