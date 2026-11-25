# Build context: backend/ (see docker-compose.yml).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first so the package layer is cached when only source files change.
COPY src/FleetMonitor.Api/FleetMonitor.Api.csproj src/FleetMonitor.Api/
RUN dotnet restore src/FleetMonitor.Api/FleetMonitor.Api.csproj

COPY src/FleetMonitor.Api/ src/FleetMonitor.Api/
RUN dotnet publish src/FleetMonitor.Api/FleetMonitor.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Non-root user provided by the official image. Listens on 8080 by default.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FleetMonitor.Api.dll"]
