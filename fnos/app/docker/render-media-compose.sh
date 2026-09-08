#!/bin/sh
set -eu

docker_dir=${1:-${TRIM_APPDEST:-}/docker}
template="$docker_dir/docker-compose.media-template.yaml"
output="$docker_dir/docker-compose.yaml"
raw_paths=${TRIM_DATA_ACCESSIBLE_PATHS:-}
error_file=${TRIM_TEMP_LOGFILE:-}

fail() {
  message=$1
  printf '%s\n' "$message" >&2
  [ -z "$error_file" ] || printf '%s\n' "$message" > "$error_file" 2>/dev/null || true
  exit 1
}

[ -f "$template" ] || fail "媒体挂载模板不存在，无法准备 fnOS Docker 项目。"

if printf '%s' "$raw_paths" | LC_ALL=C grep -q '[[:cntrl:]]'; then
  fail "媒体授权路径包含非法控制字符。"
fi

media_path=''
if [ -n "$raw_paths" ]; then
  case "$raw_paths" in
    *:*) fail "当前仅支持一个 fnOS 媒体授权目录，请只保留一个目录。" ;;
    /*) media_path=$raw_paths ;;
    *) fail "fnOS 媒体授权目录不是绝对路径。" ;;
  esac
  [ -d "$media_path" ] || fail "fnOS 已授权媒体目录不存在，拒绝创建回退挂载。"
  [ -r "$media_path" ] || fail "fnOS 已授权媒体目录不可读，拒绝创建回退挂载。"
fi

tmp="$docker_dir/.docker-compose.yaml.$$"
trap 'rm -f "$tmp"' EXIT HUP INT TERM

if [ -z "$media_path" ]; then
  sed '/# LMM_MEDIA_VOLUME/d' "$template" > "$tmp"
else
  yaml_path=$(printf '%s' "$media_path" | sed "s/'/''/g")
  awk -v media_path="$yaml_path" '
    /LMM_FNOS_MEDIA_HOST_PATH: ""/ { print "      LMM_FNOS_MEDIA_HOST_PATH: \047" media_path "\047"; next }
    /LMM_MEDIA_AUTHORIZED: "0"/ { print "      LMM_MEDIA_AUTHORIZED: \"1\""; next }
    /# LMM_MEDIA_VOLUME/ {
      print "      - type: bind"
      print "        source: \047" media_path "\047"
      print "        target: /media"
      print "        read_only: true"
      print "        bind:"
      print "          create_host_path: false"
      next
    }
    { print }
  ' "$template" > "$tmp"
fi

mv -f "$tmp" "$output"
trap - EXIT HUP INT TERM
