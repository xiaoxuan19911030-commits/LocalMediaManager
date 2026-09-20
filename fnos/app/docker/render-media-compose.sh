#!/bin/sh
set -eu

# Media authorization is rendered by the root-owned native controller. Keep
# this compatibility entrypoint non-authoritative so stale single-root logic
# cannot generate a conflicting Compose document.
controller=${TRIM_APPDEST%/target}/cmd/media_auth_controller.py
if [ -f "$controller" ]; then
  exec /usr/bin/python3 -I "$controller" refresh
fi
echo "fnOS media Compose must be rendered by the native controller" >&2
exit 1
