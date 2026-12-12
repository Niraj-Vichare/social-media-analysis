# syntax=docker/dockerfile:1
# db-migrator: one-shot DbUp runner (ADR-0003). Build context = repo root (TARGET_SPEC §12):
#   docker build -f db/migrator/Dockerfile .

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
# Restore first so the layer is cached until the project file changes.
COPY db/migrator/Enterprise.DbMigrator.csproj db/migrator/
RUN dotnet restore db/migrator/Enterprise.DbMigrator.csproj
COPY db/migrator/ db/migrator/
RUN dotnet publish db/migrator/Enterprise.DbMigrator.csproj \
      -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
# Migrations are data for this image, copied explicitly (never `COPY . .`).
COPY db/migrations/ ./migrations/
ENV Migrator__ScriptsPath=/app/migrations \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
# Non-root user shipped with the .NET 8 images (UID 1654).
USER $APP_UID
ENTRYPOINT ["dotnet", "Enterprise.DbMigrator.dll"]
