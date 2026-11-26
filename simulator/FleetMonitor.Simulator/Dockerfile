# Build context: simulator/FleetMonitor.Simulator (see docker-compose.yml).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY FleetMonitor.Simulator.csproj .
RUN dotnet restore FleetMonitor.Simulator.csproj

COPY . .
RUN dotnet publish FleetMonitor.Simulator.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "FleetMonitor.Simulator.dll"]
