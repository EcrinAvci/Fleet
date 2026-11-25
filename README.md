# FleetMonitor

Backend service and Android app that let an operations team monitor remote vehicles (drones):
registered vehicles, operational status, location, live telemetry and history, with access
restricted per fleet and role.

> Status: Phase 0 (scaffold). Sections marked _TODO_ are filled in by later phases.

## Architecture (short)

- **Backend**: ASP.NET Core (.NET 10) modular monolith, PostgreSQL via EF Core.
- **Vehicles → backend**: MQTT (Eclipse Mosquitto), backend subscribes with MQTTnet. _TODO (Phase 3)_
- **Backend → app**: SignalR. _TODO (Phase 4)_
- **Mobile**: bare React Native (TypeScript), Android APK. _TODO (Phase 5)_
- **Simulator**: .NET console app that plays the role of the drones. _TODO (Phase 3)_

## Prerequisites

| Tool | Needed for |
| --- | --- |
| Docker (Desktop) with Compose v2 | Running the stack; backend tests (Testcontainers) |
| .NET 10 SDK | Building and testing the backend locally |
| Node LTS, JDK 17, Android SDK | Building the mobile app _(Phase 5)_ |

## Configuration

All configuration comes from environment variables. `docker compose` reads them from `.env`:

```sh
cp .env.example .env    # placeholder values work for a local demo; change the passwords
```

| Variable | Purpose |
| --- | --- |
| `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD` | Database name and credentials |
| `MQTT_BACKEND_USERNAME` / `_PASSWORD` | Broker user for the API (read `vehicles/#`) |
| `MQTT_SIMULATOR_USERNAME` / `_PASSWORD` | Broker user for the simulator (write `vehicles/#`) |
| `ASPNETCORE_ENVIRONMENT` | `Production` by default (no stack traces in error responses) |
| `API_PORT` | Host port for the API (default `8080`, reachable on the LAN) |
| `POSTGRES_HOST_PORT`, `MQTT_HOST_PORT` | Host ports for Postgres / Mosquitto (bound to `127.0.0.1` only) |

## Run

```sh
docker compose up --build
curl http://localhost:8080/api/health     # -> 200 "Healthy" (503 if the database is unreachable)
```

Data is kept in the `postgres-data` volume, so it survives restarts. `docker compose down -v` wipes it.

## Tests

Docker must be running (the tests start a throwaway PostgreSQL container).

```sh
dotnet test backend/
```

## Seed users

_TODO (Phase 1)_

## Mobile app

_TODO (Phase 5)_

## Troubleshooting

- **`Bind for 0.0.0.0:5432 failed: port is already allocated`**: another Postgres is running on the host.
  Set `POSTGRES_HOST_PORT=5433` (or any free port) in `.env`. The same applies to `MQTT_HOST_PORT` and `API_PORT`.
- **`required variable ... is missing a value`**: `.env` is missing. Run `cp .env.example .env`.
