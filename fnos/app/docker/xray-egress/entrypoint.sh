#!/bin/sh
set -eu

SOURCE_CONFIG=/etc/lmm-xray-egress/node.yaml
SELECTED_NODE=${LMM_XRAY_EGRESS_NODE:-}
VALUES_FILE=$(mktemp /tmp/lmm-xray-values.XXXXXX)
RUNTIME_CONFIG=/tmp/lmm-xray-config.json

cleanup() {
  rm -f "$VALUES_FILE" "$RUNTIME_CONFIG"
}
trap cleanup EXIT HUP INT TERM

fail() {
  printf '%s\n' "LMM-XRAY-EGRESS-FAILED reason=$1" >&2
  exit 1
}

[ -n "$SELECTED_NODE" ] || fail "selected-node-missing"
case "$SELECTED_NODE" in
  *[!A-Za-z0-9._-]*) fail "selected-node-invalid" ;;
esac
[ -f "$SOURCE_CONFIG" ] || fail "private-node-config-missing"
[ -r "$SOURCE_CONFIG" ] || fail "private-node-config-unreadable"

if ! awk -v target="$SELECTED_NODE" '
  function clean(line) {
    sub(/^[^:]*:[[:space:]]*/, "", line)
    sub(/\r$/, "", line)
    sub(/^[[:space:]]+/, "", line)
    sub(/[[:space:]]+$/, "", line)
    if ((substr(line, 1, 1) == "\"" && substr(line, length(line), 1) == "\"") ||
        (substr(line, 1, 1) == "\047" && substr(line, length(line), 1) == "\047")) {
      line = substr(line, 2, length(line) - 2)
    }
    return line
  }
  function reset() {
    name = type = server = port = uuid = network = tls = flow = servername = fingerprint = publickey = shortid = ""
  }
  function emit() {
    if (name != target) return
    matches++
    if (matches == 1) {
      print type
      print server
      print port
      print uuid
      print network
      print tls
      print flow
      print servername
      print fingerprint
      print publickey
      print shortid
    }
  }
  BEGIN { active = 0; matches = 0; reset() }
  /^[[:space:]]*-[[:space:]]*name[[:space:]]*:/ {
    if (active) emit()
    reset()
    active = 1
    name = clean($0)
    next
  }
  active && /^[[:space:]]*type[[:space:]]*:/ { type = clean($0); next }
  active && /^[[:space:]]*server[[:space:]]*:/ { server = clean($0); next }
  active && /^[[:space:]]*port[[:space:]]*:/ { port = clean($0); next }
  active && /^[[:space:]]*uuid[[:space:]]*:/ { uuid = clean($0); next }
  active && /^[[:space:]]*network[[:space:]]*:/ { network = clean($0); next }
  active && /^[[:space:]]*tls[[:space:]]*:/ { tls = clean($0); next }
  active && /^[[:space:]]*flow[[:space:]]*:/ { flow = clean($0); next }
  active && /^[[:space:]]*servername[[:space:]]*:/ { servername = clean($0); next }
  active && /^[[:space:]]*client-fingerprint[[:space:]]*:/ { fingerprint = clean($0); next }
  active && /^[[:space:]]*public-key[[:space:]]*:/ { publickey = clean($0); next }
  active && /^[[:space:]]*short-id[[:space:]]*:/ { shortid = clean($0); next }
  END {
    if (active) emit()
    if (matches != 1) exit 4
  }
' "$SOURCE_CONFIG" > "$VALUES_FILE"; then
  fail "selected-node-not-unique"
fi

[ "$(wc -l < "$VALUES_FILE" | tr -d ' ')" = "11" ] || fail "selected-node-incomplete"
TYPE=$(sed -n '1p' "$VALUES_FILE")
SERVER=$(sed -n '2p' "$VALUES_FILE")
SERVER_PORT=$(sed -n '3p' "$VALUES_FILE")
UUID=$(sed -n '4p' "$VALUES_FILE")
NETWORK=$(sed -n '5p' "$VALUES_FILE")
TLS=$(sed -n '6p' "$VALUES_FILE")
FLOW=$(sed -n '7p' "$VALUES_FILE")
SERVER_NAME=$(sed -n '8p' "$VALUES_FILE")
FINGERPRINT=$(sed -n '9p' "$VALUES_FILE")
PUBLIC_KEY=$(sed -n '10p' "$VALUES_FILE")
SHORT_ID=$(sed -n '11p' "$VALUES_FILE")

[ "$TYPE" = "vless" ] || fail "selected-node-protocol-unsupported"
[ -n "$SERVER" ] || fail "selected-node-server-missing"
[ "$NETWORK" = "tcp" ] || fail "selected-node-network-unsupported"
[ "$TLS" = "true" ] || fail "selected-node-tls-required"
[ "$FLOW" = "xtls-rprx-vision" ] || fail "selected-node-flow-unsupported"
case "$SERVER_PORT" in ''|*[!0-9]*) fail "selected-node-port-invalid" ;; esac
[ "$SERVER_PORT" -ge 1 ] && [ "$SERVER_PORT" -le 65535 ] || fail "selected-node-port-invalid"
printf '%s' "$UUID" | grep -Eq '^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$' || fail "selected-node-uuid-invalid"
printf '%s' "$SERVER_NAME" | grep -Eq '^[A-Za-z0-9.-]+$' || fail "selected-node-server-name-invalid"
printf '%s' "$FINGERPRINT" | grep -Eq '^[A-Za-z0-9._-]+$' || fail "selected-node-fingerprint-invalid"
printf '%s' "$PUBLIC_KEY" | grep -Eq '^[A-Za-z0-9_-]+$' || fail "selected-node-public-key-invalid"
printf '%s' "$SHORT_ID" | grep -Eq '^[0-9A-Fa-f]{1,16}$' || fail "selected-node-short-id-invalid"

umask 077
cat > "$RUNTIME_CONFIG" <<EOF
{
  "log": {"loglevel": "warning"},
  "inbounds": [{
    "tag": "scraper-http-in",
    "listen": "0.0.0.0",
    "port": 18080,
    "protocol": "http",
    "settings": {}
  }],
  "outbounds": [{
    "tag": "japan-vless-reality",
    "protocol": "vless",
    "settings": {
      "vnext": [{
        "address": "$SERVER",
        "port": $SERVER_PORT,
        "users": [{"id": "$UUID", "encryption": "none", "flow": "$FLOW"}]
      }]
    },
    "streamSettings": {
      "network": "tcp",
      "security": "reality",
      "realitySettings": {
        "serverName": "$SERVER_NAME",
        "fingerprint": "$FINGERPRINT",
        "publicKey": "$PUBLIC_KEY",
        "shortId": "$SHORT_ID"
      }
    }
  }]
}
EOF

if ! /usr/bin/xray -test -config "$RUNTIME_CONFIG" >/dev/null 2>&1; then
  fail "generated-config-invalid"
fi

printf '%s\n' "LMM-XRAY-EGRESS-CONFIG node=$SELECTED_NODE server=$SERVER port=$SERVER_PORT sni=$SERVER_NAME fingerprint=$FINGERPRINT uuid_configured=1 public_key_configured=1 short_id_configured=1"
printf '%s\n' 'LMM-XRAY-EGRESS-READY protocol=vless-reality listen=18080'
exec /usr/bin/xray -config "$RUNTIME_CONFIG"
