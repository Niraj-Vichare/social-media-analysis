FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY services/Enterprise.FakeMetaProducer/ Enterprise.FakeMetaProducer/

RUN dotnet publish Enterprise.FakeMetaProducer/Enterprise.FakeMetaProducer.csproj \
    -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
# Copy CSV data and config into the final image
COPY services/Enterprise.FakeMetaProducer/Data/ ./Data/
COPY services/Enterprise.FakeMetaProducer/appsettings.json ./appsettings.json

ENTRYPOINT ["dotnet", "Enterprise.FakeMetaProducer.dll"]
