# fnOS Gateway image for Local Media Manager.
#
# Why this exists: shipping the upstream multi-platform `nginx:1.27-alpine`
# tag in the offline bundle produced an OCI index that lists 16 platform
# manifests while `docker save` only contains the linux/amd64 blobs. fnOS
# skips such an incomplete image on import, so the Gateway image silently
# never arrived on the NAS. Building it here yields a single-platform,
# versioned image packaged exactly like Server and Remote Edge, and its tag
# is never shared with an older LMM release.
#
# Content is the unchanged upstream nginx image (pinned by index digest);
# configuration still comes from the package (gateway-entrypoint.sh and
# nginx.conf.template mounted from /app/target).
FROM nginx:1.27-alpine@sha256:65645c7bb6a0661892a8b03b89d0743208a18dd2f3f17a54ef4b76fb8e2f2a10

ARG SOURCE_REVISION=unknown
ARG RELEASE_VERSION=unknown
LABEL org.opencontainers.image.title="Local Media Manager fnOS Gateway" \
      org.opencontainers.image.source="https://github.com/xiaoxuan19911030-commits/LocalMediaManager" \
      org.opencontainers.image.revision=$SOURCE_REVISION \
      org.opencontainers.image.version=$RELEASE_VERSION \
      org.opencontainers.image.base.name="docker.io/library/nginx:1.27-alpine"
