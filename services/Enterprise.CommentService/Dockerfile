# comment-service — build with context = repo root:
#   docker build -f services/Enterprise.CommentService/Dockerfile .
# Only the three needed project folders are copied (TARGET_SPEC §12); no .env or secrets enter the image.

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first (layer cache): project files only.
COPY services/Enterprise.Shared/Enterprise.Shared.csproj services/Enterprise.Shared/
COPY services/Enterprise.Shared.Web/Enterprise.Shared.Web.csproj services/Enterprise.Shared.Web/
COPY services/Enterprise.CommentService/Enterprise.CommentService.csproj services/Enterprise.CommentService/
RUN dotnet restore services/Enterprise.CommentService/Enterprise.CommentService.csproj

COPY services/Enterprise.Shared/ services/Enterprise.Shared/
COPY services/Enterprise.Shared.Web/ services/Enterprise.Shared.Web/
COPY services/Enterprise.CommentService/ services/Enterprise.CommentService/
RUN dotnet publish services/Enterprise.CommentService/Enterprise.CommentService.csproj \
      -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
COPY --from=build /app/publish .
# Non-root: the aspnet:8.0 image ships the unprivileged `app` user (UID 1654).
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Enterprise.CommentService.dll"]
