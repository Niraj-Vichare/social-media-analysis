FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
EXPOSE 50052

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY services/Enterprise.Shared/ Enterprise.Shared/
COPY services/Enterprise.SpamFilterDetection/ Enterprise.SpamFilterDetection/

COPY protos/ /protos/

RUN dotnet publish Enterprise.SpamFilterDetection/Enterprise.SpamFilterDetection.csproj \
    -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Enterprise.SpamFilterDetection.dll"]