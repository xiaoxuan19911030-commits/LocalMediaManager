# Fixed Debian/glibc runtime for LMM Server.  Keep this file independent from
# application sources so an application-only rebuild reuses the FFmpeg layer.
FROM mcr.microsoft.com/dotnet/aspnet:8.0

ARG RUNTIME_LOCK=debian-bookworm-ffmpeg-vaapi-20261223
LABEL org.opencontainers.image.title="Local Media Manager Server runtime" \
      org.opencontainers.image.description="Pinned Debian/glibc runtime with curl, FFmpeg, VAAPI drivers and fonts" \
      org.opencontainers.image.version="$RUNTIME_LOCK"

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        curl \
        ffmpeg \
        libfontconfig1 \
        libfreetype6 \
        libva2 \
        libva-drm2 \
        intel-media-va-driver \
        i965-va-driver \
        mesa-va-drivers \
        vainfo \
    && rm -rf /var/lib/apt/lists/*
