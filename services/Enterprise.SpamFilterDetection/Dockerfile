# spam-detection — build with context = repo root (TARGET_SPEC §12):
#   docker build -f services/Enterprise.SpamFilterDetection/Dockerfile .
# Redis:Configuration (contains the Redis password) comes from env at runtime (Redis__Configuration), never the image.
# Health: grpc.health.v1 on the same h2c port; probe: grpc_health_probe -addr=127.0.0.1:50052 (amd64 binary).

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore layer: project file only; the proto path in the csproj is relative (../../protos/...).
COPY services/Enterprise.SpamFilterDetection/Enterprise.SpamFilterDetection.csproj services/Enterprise.SpamFilterDetection/
RUN dotnet restore services/Enterprise.SpamFilterDetection/Enterprise.SpamFilterDetection.csproj

COPY protos/spam/ protos/spam/
COPY services/Enterprise.SpamFilterDetection/ services/Enterprise.SpamFilterDetection/
RUN dotnet publish services/Enterprise.SpamFilterDetection/Enterprise.SpamFilterDetection.csproj \
    -c Release -o /app/publish --no-restore /p:UseAppHost=false

# grpc.health.v1 probe used by the compose healthcheck (/usr/local/bin/grpc_health_probe). Pinned release binary.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS probe
ARG GRPC_HEALTH_PROBE_VERSION=v0.4.35
# BuildKit sets TARGETARCH (amd64|arm64) so the probe matches the image platform.
# TODO(tech-debt TD-SUPPLY-01): verify a pinned SHA-256 of the probe binary.
ARG TARGETARCH=amd64
RUN curl -fsSL -o /grpc_health_probe \
      "https://github.com/grpc-ecosystem/grpc-health-probe/releases/download/${GRPC_HEALTH_PROBE_VERSION}/grpc_health_probe-linux-${TARGETARCH}" \
    && chmod 0755 /grpc_health_probe

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
ENV DOTNET_RUNNING_IN_CONTAINER=true
COPY --from=probe /grpc_health_probe /usr/local/bin/grpc_health_probe
COPY --from=build /app/publish .
# The aspnet:8.0 image ships a non-root "app" user (uid 1654).
USER app
EXPOSE 50052
ENTRYPOINT ["dotnet", "Enterprise.SpamFilterDetection.dll"]
