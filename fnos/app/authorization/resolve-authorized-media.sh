#!/bin/sh
set -eu

# Resolve the fnOS administrator-selected shared media directory.  fnOS may
# omit TRIM_DATA_ACCESSIBLE_PATHS outside the callback that received the
# authorization context, so callbacks query the official open API and persist
# only the resulting host path in the package run directory.  No token is
# ever written to disk or emitted.

cache_root=${TRIM_PKGVAR:-}
cache_file=${cache_root:+${cache_root}/run/fnos-authorized-media-path}
source_kind=''
raw_paths=${TRIM_DATA_ACCESSIBLE_PATHS:-}

write_cache() {
  [ -n "$cache_file" ] || return 0
  mkdir -p "${cache_root}/run" 2>/dev/null || return 0
  if [ -n "$1" ]; then
    tmp="$cache_file.$$.tmp"
    printf '%s\n' "$1" > "$tmp" 2>/dev/null || { rm -f "$tmp" 2>/dev/null || true; return 0; }
    chmod 600 "$tmp" 2>/dev/null || true
    mv -f "$tmp" "$cache_file" 2>/dev/null || rm -f "$tmp" 2>/dev/null || true
  else
    rm -f "$cache_file" 2>/dev/null || true
  fi
}

# The official API is authoritative whenever the platform injects a token.
# Do not let a stale callback environment value mask authorization changes.
if [ -n "${TRIM_API_TOKEN:-}" ] && command -v curl >/dev/null 2>&1; then
  request='{"reqId":"lmm-media-paths","req":"trim.file.getSharedAccessibleFolders","appName":"localmediamanager","data":{}}'
  response=$(curl --silent --show-error \
    --unix-socket /var/run/trim_open_gateway_apiscope.socket \
    -X POST http://localhost/api/v1/trimapp \
    -H 'Content-Type: application/json' \
    -H "Authorization: Bearer ${TRIM_API_TOKEN}" \
    -d "$request" 2>/dev/null || true)
  compact_response=$(printf '%s' "$response" | tr -d '\r\n')
  api_code=$(printf '%s' "$compact_response" | sed -n 's/.*"code"[[:space:]]*:[[:space:]]*\([0-9][0-9]*\).*/\1/p' | head -n 1)
  if [ "$api_code" = '0' ]; then
    # The supported release path is a single shared media root.  Do not
    # manufacture a multi-root bind or reinterpret an empty result.
    raw_paths=$(printf '%s' "$compact_response" |
      sed -n 's/.*"paths"[[:space:]]*:[[:space:]]*\[[[:space:]]*"\([^"\\]*\)".*/\1/p' |
      head -n 1)
    if [ -n "$raw_paths" ]; then
      source_kind='official-open-api'
      write_cache "$raw_paths"
    else
      source_kind='official-open-api-empty'
      write_cache ''
    fi
  elif [ -n "$response" ]; then
    # Keep the explicit unauthorized state when the platform reports no
    # accessible folders or an authorization error; never use a fake fallback.
    raw_paths=''
    source_kind='official-open-api-empty'
    write_cache ''
  fi
elif [ -n "$raw_paths" ]; then
  source_kind='lifecycle-environment'
fi

if [ -z "$raw_paths" ] && [ -n "$cache_file" ] && [ -f "$cache_file" ] && [ -z "${TRIM_API_TOKEN:-}" ]; then
  raw_paths=$(sed -n '1p' "$cache_file" 2>/dev/null || true)
  [ -z "$raw_paths" ] || source_kind='persisted-open-api'
fi

export TRIM_DATA_ACCESSIBLE_PATHS="$raw_paths"
export LMM_FNOS_MEDIA_AUTH_SOURCE="${source_kind:-none}"
