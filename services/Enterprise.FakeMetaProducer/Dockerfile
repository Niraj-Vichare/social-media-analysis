# Demo producer (one-shot console app). Build context = repo root.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY services/Enterprise.Shared/Enterprise.Shared.csproj services/Enterprise.Shared/
COPY services/Enterprise.FakeMetaProducer/Enterprise.FakeMetaProducer.csproj services/Enterprise.FakeMetaProducer/
RUN dotnet restore services/Enterprise.FakeMetaProducer/Enterprise.FakeMetaProducer.csproj
COPY services/Enterprise.Shared/ services/Enterprise.Shared/
COPY services/Enterprise.FakeMetaProducer/*.cs services/Enterprise.FakeMetaProducer/
COPY services/Enterprise.FakeMetaProducer/Csv/ services/Enterprise.FakeMetaProducer/Csv/
COPY services/Enterprise.FakeMetaProducer/appsettings.json services/Enterprise.FakeMetaProducer/
COPY services/Enterprise.FakeMetaProducer/Data/demo_comments.csv services/Enterprise.FakeMetaProducer/Data/
RUN dotnet publish services/Enterprise.FakeMetaProducer/Enterprise.FakeMetaProducer.csproj \
    -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:8.0
WORKDIR /app
COPY --from=build /app/publish .
# Writes nothing to disk: compatible with a read-only root filesystem.
USER $APP_UID
ENTRYPOINT ["dotnet", "Enterprise.FakeMetaProducer.dll"]
