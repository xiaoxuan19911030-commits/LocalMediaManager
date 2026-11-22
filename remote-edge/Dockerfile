FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /app
COPY Directory.Build.props VERSION ./
COPY remote-edge/LocalMediaManager.RemoteEdge.csproj remote-edge/
COPY remote-edge/*.cs remote-edge/
COPY remote-edge/entrypoint.sh remote-edge/
RUN dotnet publish remote-edge/LocalMediaManager.RemoteEdge.csproj -c Release -p:DebugType=None -p:DebugSymbols=false -p:PublishReadyToRun=true -o /out \
    && rm -f /out/*.pdb
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
ARG SOURCE_REVISION=unknown
ARG RELEASE_VERSION=unknown
LABEL org.opencontainers.image.source="https://github.com/xiaoxuan19911030-commits/LocalMediaManager" \
      org.opencontainers.image.revision=$SOURCE_REVISION \
      org.opencontainers.image.version=$RELEASE_VERSION
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
ENV DOTNET_gcServer=0 \
    DOTNET_GCConserveMemory=5
WORKDIR /app
COPY --from=build /out .
COPY remote-edge/entrypoint.sh /entrypoint.sh
RUN chmod +x /entrypoint.sh
ENTRYPOINT ["/entrypoint.sh"]
