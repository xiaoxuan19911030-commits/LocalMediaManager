# Fixed Debian/glibc runtime for LMM Server.  Keep this file independent from
# application sources so an application-only rebuild reuses the FFmpeg layer.
FROM mcr.microsoft.com/dotnet/aspnet:8.0

ARG RUNTIME_LOCK=debian-bookworm-ffmpeg-20261028
LABEL org.opencontainers.image.title="Local Media Manager Server runtime" \
      org.opencontainers.image.description="Pinned Debian/glibc runtime with curl, FFmpeg and fonts" \
      org.opencontainers.image.version="$RUNTIME_LOCK"

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl ffmpeg libfontconfig1 libfreetype6 \
    && rm -rf /var/lib/apt/lists/*
