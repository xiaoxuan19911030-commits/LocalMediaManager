#!/bin/sh
# Runs only in a disposable local build container, without the Docker socket.
set -eu
case "${1:-}" in check|build) ;; *) exit 2 ;; esac
test "$(id -u)" = 0
test ! -e /work/package
test -f /source/manifest
# Refuse links before copying a release staging tree.
test -z "$(find /source -type l -print -quit)"
cp -R /source /work/package
find /work/package -type d -exec chmod 755 {} +
find /work/package -type f -exec chmod 644 {} +
find /work/package/cmd -type f ! -name '*.yaml' -exec chmod 755 {} +
# Single Compose source: the trusted native template is byte-identical to the
# packaged Compose that fnOS App Center runs.
cmp /work/package/cmd/media-auth.compose.yaml /work/package/app/docker/docker-compose.yaml
for retired in cmd/image_update_controller.py cmd/lifecycle_preflight.py app/docker/docker-compose.media-template.yaml app/docker/scraper-proxy app/docker/xray-egress; do
    test ! -e "/work/package/$retired"
done
for item in cmd cmd/main cmd/media_auth_controller.py cmd/scraper_deploy_controller.py cmd/image_preflight.py cmd/image_retention.py cmd/data_source_guard.py cmd/lifecycle_timing.py cmd/media-auth.compose.yaml; do
    case "$item" in *.yaml) expected=644 ;; *) expected=755 ;; esac
    test "$(stat -c '%u:%g:%a' "/work/package/$item")" = "0:0:$expected"
done
echo NATIVE_LINUX_STAGING_PERMISSIONS=PASS
if [ "$1" = check ]; then exit 0; fi
test -f /tool/fnpack
test ! -e /output/localmediamanager.fpk
cp /tool/fnpack /work/fnpack
chmod 755 /work/fnpack
cd /work
/work/fnpack build --directory /work/package
test -s /work/localmediamanager.fpk
mkdir /work/audit
tar -xzf /work/localmediamanager.fpk -C /work/audit
for item in cmd cmd/main cmd/media_auth_controller.py cmd/scraper_deploy_controller.py cmd/image_preflight.py cmd/image_retention.py cmd/data_source_guard.py cmd/lifecycle_timing.py cmd/media-auth.compose.yaml; do
    case "$item" in *.yaml) expected=644 ;; *) expected=755 ;; esac
    test "$(stat -c '%u:%g:%a' "/work/audit/$item")" = "0:0:$expected"
done
for item in main media_auth_controller.py scraper_deploy_controller.py image_preflight.py image_retention.py data_source_guard.py lifecycle_timing.py media-auth.compose.yaml install_callback upgrade_callback config_callback install_init upgrade_init; do
    cmp "/work/package/cmd/$item" "/work/audit/cmd/$item"
done
mkdir /work/audit/app
tar -xzf /work/audit/app.tgz -C /work/audit/app
test -s /work/audit/app/docker/docker-compose.yaml
cmp /work/package/app/docker/docker-compose.yaml /work/audit/app/docker/docker-compose.yaml
cmp /work/audit/cmd/media-auth.compose.yaml /work/audit/app/docker/docker-compose.yaml
echo FINAL_FPK_NATIVE_PERMISSIONS_AND_CONTENT=PASS
# Output is the untouched official fnpack artifact; never re-tar it.
cp /work/localmediamanager.fpk /output/localmediamanager.fpk
