# Standard Docker Web UI + API Reverse Proxy image for Local Media Manager.
# Serves the compiled React SPA and forwards /api requests with the shared
# Server session token so Synology / UGREEN / QNAP / Unraid / standalone
# Docker users can open http://<NAS_IP>:8088 directly.
FROM nginx:1.27-alpine@sha256:65645c7bb6a0661892a8b03b89d0743208a18dd2f3f17a54ef4b76fb8e2f2a10

ARG SOURCE_REVISION=unknown
ARG RELEASE_VERSION=unknown
LABEL org.opencontainers.image.title="Local Media Manager Web" \
      org.opencontainers.image.source="https://github.com/xiaoxuan19911030-commits/LocalMediaManager" \
      org.opencontainers.image.revision=$SOURCE_REVISION \
      org.opencontainers.image.version=$RELEASE_VERSION \
      org.opencontainers.image.base.name="docker.io/library/nginx:1.27-alpine"

COPY dist/ /usr/share/nginx/html/
COPY deploy/docker/nginx.conf.template /etc/nginx/templates/default.conf.template
COPY deploy/docker/web-entrypoint.sh /usr/local/bin/web-entrypoint.sh
RUN chmod +x /usr/local/bin/web-entrypoint.sh

ENV NGINX_ENVSUBST_VARS=LMM_BRIDGE_TOKEN
EXPOSE 80
ENTRYPOINT ["/bin/sh", "/usr/local/bin/web-entrypoint.sh"]
