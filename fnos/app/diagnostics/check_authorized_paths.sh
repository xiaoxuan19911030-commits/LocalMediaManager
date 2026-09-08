#!/bin/bash
set -u

phase="${1:-unknown}"
raw_paths="${TRIM_DATA_ACCESSIBLE_PATHS:-}"
result_dir="${TRIM_PKGVAR:-}/run"
result_file="$result_dir/authorization-diagnostics.json"

[ -n "${TRIM_PKGVAR:-}" ] || exit 0
mkdir -p "$result_dir" 2>/dev/null || exit 0

json_string() {
  local value="${1-}"
  value=${value//\\/\\\\}
  value=${value//\"/\\\"}
  value=${value//$'\b'/\\b}
  value=${value//$'\f'/\\f}
  value=${value//$'\n'/\\n}
  value=${value//$'\r'/\\r}
  value=${value//$'\t'/\\t}
  printf '"%s"' "$value"
}

json_number_or_null() {
  case "${1-}" in
    ''|*[!0-9]*) printf 'null' ;;
    *) printf '%s' "$1" ;;
  esac
}

actual_username=$(id -un 2>/dev/null || true)
actual_uid=$(id -u 2>/dev/null || true)
actual_gid=$(id -g 2>/dev/null || true)
generated_at=$(date -u '+%Y-%m-%dT%H:%M:%SZ' 2>/dev/null || true)

IFS=':' read -r -a authorized_paths <<< "$raw_paths"
tmp_file="$result_dir/.authorization-diagnostics.$$.tmp"

{
  printf '{\n'
  printf '  "schemaVersion": 1,\n'
  printf '  "diagnosticsOrigin": "fnos-package-lifecycle",\n'
  printf '  "lifecycle": '; json_string "$phase"; printf ',\n'
  printf '  "generatedAt": '; json_string "$generated_at"; printf ',\n'
  printf '  "environment": {\n'
  printf '    "trimDataAccessiblePaths": '; json_string "$raw_paths"; printf ',\n'
  printf '    "authorizationSource": '; json_string "${LMM_FNOS_MEDIA_AUTH_SOURCE:-none}"; printf '\n'
  printf '  },\n'
  printf '  "process": {\n'
  printf '    "actualUsername": '; json_string "$actual_username"; printf ',\n'
  printf '    "actualUid": '; json_number_or_null "$actual_uid"; printf ',\n'
  printf '    "actualGid": '; json_number_or_null "$actual_gid"; printf ',\n'
  printf '    "trimUsername": '; json_string "${TRIM_USERNAME:-}"; printf ',\n'
  printf '    "trimUid": '; json_number_or_null "${TRIM_UID:-}"; printf ',\n'
  printf '    "trimGid": '; json_number_or_null "${TRIM_GID:-}"; printf ',\n'
  printf '    "trimRunUsername": '; json_string "${TRIM_RUN_USERNAME:-}"; printf ',\n'
  printf '    "trimRunUid": '; json_number_or_null "${TRIM_RUN_UID:-}"; printf ',\n'
  printf '    "trimRunGid": '; json_number_or_null "${TRIM_RUN_GID:-}"; printf '\n'
  printf '  },\n'
  printf '  "paths": [\n'

  first=true
  for authorized_path in "${authorized_paths[@]}"; do
    [ -n "$authorized_path" ] || continue
    exists=false
    can_enter=false
    can_list=false
    sample_file=''
    can_read_sample=null

    [ -d "$authorized_path" ] && exists=true
    (cd -- "$authorized_path" >/dev/null 2>&1) && can_enter=true
    ls -A -- "$authorized_path" >/dev/null 2>&1 && can_list=true
    sample_file=$(find "$authorized_path" -maxdepth 1 -type f -print -quit 2>/dev/null || true)
    if [ -n "$sample_file" ]; then
      can_read_sample=false
      head -c 1 -- "$sample_file" >/dev/null 2>&1 && can_read_sample=true
    fi

    $first || printf ',\n'
    first=false
    printf '    {\n'
    printf '      "path": '; json_string "$authorized_path"; printf ',\n'
    printf '      "exists": %s,\n' "$exists"
    printf '      "canEnter": %s,\n' "$can_enter"
    printf '      "canList": %s,\n' "$can_list"
    if [ -n "$sample_file" ]; then
      printf '      "sampleFile": '; json_string "$sample_file"; printf ',\n'
    else
      printf '      "sampleFile": null,\n'
    fi
    printf '      "canReadSampleFile": %s\n' "$can_read_sample"
    printf '    }'
  done

  printf '\n  ]\n'
  printf '}\n'
} > "$tmp_file" 2>/dev/null || { rm -f "$tmp_file" 2>/dev/null || true; exit 0; }

mv -f "$tmp_file" "$result_file" 2>/dev/null || rm -f "$tmp_file" 2>/dev/null || true
exit 0
