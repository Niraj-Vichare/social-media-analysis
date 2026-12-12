# ingestion-service — build with context = repo root (TARGET_SPEC §12):
#   docker build -f services/Enterprise.IngestionService/Dockerfile .
# Secrets (ConnectionStrings__Default, Meta__AppSecret, Meta__VerifyToken) come from env at runtime, never the image.

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore layer: project files only, preserving the relative layout used by ProjectReference / Protobuf paths.
COPY services/Enterprise.Shared/Enterprise.Shared.csproj services/Enterprise.Shared/
COPY services/Enterprise.Shared.Web/Enterprise.Shared.Web.csproj services/Enterprise.Shared.Web/
COPY services/Enterprise.IngestionService/Enterprise.IngestionService.csproj services/Enterprise.IngestionService/
RUN dotnet restore services/Enterprise.IngestionService/Enterprise.IngestionService.csproj

COPY protos/creator/ protos/creator/
COPY services/Enterprise.Shared/ services/Enterprise.Shared/
COPY services/Enterprise.Shared.Web/ services/Enterprise.Shared.Web/
COPY services/Enterprise.IngestionService/ services/Enterprise.IngestionService/
RUN dotnet publish services/Enterprise.IngestionService/Enterprise.IngestionService.csproj \
    -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
COPY --from=build /app/publish .
# The aspnet:8.0 image ships a non-root "app" user (uid 1654).
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Enterprise.IngestionService.dll"]
