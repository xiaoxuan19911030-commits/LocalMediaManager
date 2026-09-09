#!/bin/sh
set -eu
root=$(mktemp -d)
trap 'rm -rf "$root"' EXIT HUP INT TERM
mkdir -p "$root/bin"
printf '%s\n' '#!/bin/sh' 'printf %s "{\"code\":0,\"msg\":\"\",\"data\":{\"paths\":[\"/authorized\"]}}"' > "$root/bin/curl"
chmod +x "$root/bin/curl"
resolver="$PWD/fnos/app/authorization/resolve-authorized-media.sh"
PATH="$root/bin:$PATH" TRIM_PKGVAR="$root" TRIM_API_TOKEN=regression-token TRIM_DATA_ACCESSIBLE_PATHS='' \
  bash -c ". '$resolver'; test \"\$TRIM_DATA_ACCESSIBLE_PATHS\" = /authorized; test \"\$LMM_FNOS_MEDIA_AUTH_SOURCE\" = official-open-api"
test "$(cat "$root/run/fnos-authorized-media-path")" = /authorized
printf '%s\n' '#!/bin/sh' 'printf %s "{\"code\":0,\"msg\":\"\",\"data\":{\"paths\":[]}}"' > "$root/bin/curl"
chmod +x "$root/bin/curl"
PATH="$root/bin:$PATH" TRIM_PKGVAR="$root" TRIM_API_TOKEN=regression-token TRIM_DATA_ACCESSIBLE_PATHS=/stale \
  bash -c ". '$resolver'; test -z \"\$TRIM_DATA_ACCESSIBLE_PATHS\"; test ! -s '$root/run/fnos-authorized-media-path'"
TRIM_PKGVAR="$root" TRIM_API_TOKEN='' TRIM_DATA_ACCESSIBLE_PATHS='' \
  bash -c ". '$resolver'; test -z \"\$TRIM_DATA_ACCESSIBLE_PATHS\""
printf '%s\n' 'OFFICIAL_AUTHORIZATION_API_RESOLVER=PASS'
