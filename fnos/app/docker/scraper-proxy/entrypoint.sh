#!/bin/sh
set -eu

BASE_CONFIG=/opt/lmm-scraper-proxy/squid.conf
UPSTREAM_CONFIG=/etc/lmm-scraper-proxy/upstream.conf
RUNTIME_CONFIG=/tmp/lmm-squid.conf
ORIGINAL_ENTRYPOINT=/usr/local/bin/entrypoint.sh

fail() {
  printf '%s\n' "LMM-SCRAPER-PROXY-FAILED reason=$1" >&2
  exit 1
}

[ -r "$BASE_CONFIG" ] || fail "base-config-unreadable"
[ -x "$ORIGINAL_ENTRYPOINT" ] || fail "image-entrypoint-unavailable"
[ -f "$UPSTREAM_CONFIG" ] || fail "upstream-config-missing path=$UPSTREAM_CONFIG"
[ -r "$UPSTREAM_CONFIG" ] || fail "upstream-config-unreadable path=$UPSTREAM_CONFIG"

if ! awk '
  /^[[:space:]]*($|#)/ { next }
  /^[[:space:]]*cache_peer[[:space:]]+/ {
    is_default = 0
    for (i = 1; i <= NF; i++) if ($i == "default") is_default = 1
    if ($3 == "parent" && is_default) parent = 1
    next
  }
  { invalid = 1 }
  END { exit(parent && !invalid ? 0 : 1) }
' "$UPSTREAM_CONFIG"; then
  fail "upstream-config-invalid expected=cache_peer-parent-default-only"
fi

umask 077
cp "$BASE_CONFIG" "$RUNTIME_CONFIG"
printf '\ninclude %s\n' "$UPSTREAM_CONFIG" >> "$RUNTIME_CONFIG"
printf '%s\n' 'prefer_direct off' 'never_direct allow all' >> "$RUNTIME_CONFIG"

if ! squid -k parse -f "$RUNTIME_CONFIG" >/dev/null 2>&1; then
  fail "configuration-parse-failed"
fi

printf '%s\n' 'LMM-SCRAPER-PROXY-READY mode=parent-only parent=xray-egress:18080 direct=disabled access_log=/var/log/squid/access.log'
exec "$ORIGINAL_ENTRYPOINT" -f "$RUNTIME_CONFIG" -NYC
