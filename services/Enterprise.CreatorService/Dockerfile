# creator-service (TARGET_SPEC §12). Build context = repo root:
#   docker build -f services/Enterprise.CreatorService/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
# Only what the build needs; never `COPY . .` (no .env, no other services).
COPY protos/creator/ protos/creator/
COPY services/Enterprise.Shared.Web/ services/Enterprise.Shared.Web/
COPY services/Enterprise.CreatorService/ services/Enterprise.CreatorService/
RUN rm -rf services/Enterprise.Shared.Web/bin services/Enterprise.Shared.Web/obj \
           services/Enterprise.CreatorService/bin services/Enterprise.CreatorService/obj \
 && dotnet publish services/Enterprise.CreatorService/Enterprise.CreatorService.csproj \
      -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
# /keys is a volume holding the JWT signing key and the Data Protection key ring (secrets; never baked in).
RUN mkdir -p /keys && chown "$APP_UID" /keys && chmod 700 /keys
COPY --from=build /app/publish .
# Kestrel endpoints come from appsettings (Rest 8080 Http1, Grpc 8081 Http2); clear the image default port.
ENV ASPNETCORE_HTTP_PORTS= \
    Jwt__PrivateKeyPath=/keys/jwt-signing.pem \
    DataProtection__KeysPath=/keys/dataprotection
USER $APP_UID
# 8080 REST (HTTP/1.1, via gateway) · 8081 gRPC h2c (internal only; do not publish)
EXPOSE 8080 8081
ENTRYPOINT ["dotnet", "Enterprise.CreatorService.dll"]
