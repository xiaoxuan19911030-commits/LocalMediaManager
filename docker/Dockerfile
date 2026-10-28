ARG LMM_RUNTIME_IMAGE=lmm-server-runtime:ffmpeg-current
FROM ${LMM_RUNTIME_IMAGE} AS runtime
ARG LMM_RUNTIME_LOCK=debian-bookworm-ffmpeg-20261028
LABEL org.opencontainers.image.title="Local Media Manager Server runtime" \
      org.opencontainers.image.description="Pinned Debian/glibc runtime with curl, FFmpeg and fonts" \
      org.opencontainers.image.version="$LMM_RUNTIME_LOCK"
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl ffmpeg libfontconfig1 libfreetype6 \
    && rm -rf /var/lib/apt/lists/*

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props VERSION ./
COPY backend/LocalMediaManager.Bridge/LocalMediaManager.Bridge.csproj backend/LocalMediaManager.Bridge/
RUN dotnet restore backend/LocalMediaManager.Bridge/LocalMediaManager.Bridge.csproj
COPY backend/LocalMediaManager.Bridge/ backend/LocalMediaManager.Bridge/
RUN dotnet publish backend/LocalMediaManager.Bridge/LocalMediaManager.Bridge.csproj -c Release -r linux-x64 --self-contained false -o /out \
    && rm -rf /out/AppResources/AI/Models \
    && rm -f /out/models/*.onnx \
    && rm -f /out/onnxruntime.dll /out/onnxruntime_providers_shared.dll
COPY backend/LocalMediaManager.Migration/LocalMediaManager.Migration.csproj backend/LocalMediaManager.Migration/
COPY backend/LocalMediaManager.Migration/ backend/LocalMediaManager.Migration/
RUN dotnet publish backend/LocalMediaManager.Migration/LocalMediaManager.Migration.csproj -c Release -r linux-x64 --self-contained false -o /migration

FROM runtime AS final
ARG SOURCE_REVISION=unknown
ARG RELEASE_VERSION=unknown
ARG LMM_RUNTIME_LOCK=debian-bookworm-ffmpeg-20261028
LABEL org.opencontainers.image.source="https://github.com/xiaoxuan19911030-commits/LocalMediaManager" \
      org.opencontainers.image.revision=$SOURCE_REVISION \
      org.opencontainers.image.version=$RELEASE_VERSION \
      org.opencontainers.image.base.version=$LMM_RUNTIME_LOCK
ENV LMM_SOURCE_REVISION=$SOURCE_REVISION
WORKDIR /app
COPY --from=build /out/ ./
COPY --from=build /migration/ /migration/
COPY docker/entrypoint.sh /entrypoint.sh
RUN chmod +x /entrypoint.sh
ENV ASPNETCORE_URLS=http://0.0.0.0:47831 \
    LMM_BRIDGE_URL=http://0.0.0.0:47831 \
    LMM_LEGACY_ROOT=/data \
    LMM_MODEL_ROOT=/models
VOLUME ["/data", "/models", "/cache"]
EXPOSE 47831
ENTRYPOINT ["/entrypoint.sh"]
