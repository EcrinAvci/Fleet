# FleetMonitor

Backend service and Android app that let an operations team monitor remote vehicles (drones):
registered vehicles, operational status, location, live telemetry and history, with access
restricted per fleet and role.

> Status: Phase 2 (access and REST). Sections marked _TODO_ are filled in by later phases.

## Architecture (short)

- **Backend**: ASP.NET Core (.NET 10) modular monolith, PostgreSQL via EF Core (migrations applied at startup).
- **Auth**: ASP.NET Core Identity (password hashing, lockout) + own JWT access tokens (15 min) and rotating refresh tokens (7 days, stored hashed).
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
| `Jwt__SigningKey` | HMAC-SHA256 key for access tokens, at least 32 characters (`openssl rand -base64 48`). The API refuses to start without it |
| `Seed__Enabled` | **Demo only.** `true` creates the demo fleets, drones and users on startup if they are missing (idempotent; never overwrites). Default `false` |

Other settings have defaults in `backend/src/FleetMonitor.Api/appsettings.json` and can be overridden the same way
(`Jwt__AccessTokenMinutes`, `Jwt__RefreshTokenDays`, `LoginRateLimit__PermitLimit`, `LoginRateLimit__WindowSeconds`).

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

## Backend development without Docker for the API

```sh
docker compose up -d postgres mosquitto
export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=fleetmonitor;Username=fleetmonitor;Password=change-me-postgres"
export Jwt__SigningKey="local-dev-signing-key-at-least-32-characters" Seed__Enabled=true
dotnet run --project backend/src/FleetMonitor.Api

# New migration. The connection string only has to be set; port 1 makes sure EF cannot reach a real database.
dotnet tool restore
ConnectionStrings__Postgres="Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x" \
  dotnet ef migrations add <Name> --project backend/src/FleetMonitor.Api --output-dir Infrastructure/Persistence/Migrations
```

## Seed users (demo only, `Seed__Enabled=true`)

Password for all: `Demo123!`

| Email | Role | Fleets |
| --- | --- | --- |
| `admin@demo.local` | Admin | all (Admin sees every fleet) |
| `operator.ist@demo.local` | Operator | Istanbul |
| `viewer.ank@demo.local` | Viewer | Ankara |
| `operator.all@demo.local` | Operator | Istanbul, Ankara |

Fleets `Istanbul` and `Ankara`; drones `DRN-IST-01..03` and `DRN-ANK-01..03`.

## Authentication

```sh
curl -s -X POST http://localhost:8080/api/auth/login -H 'content-type: application/json' \
  -d '{"email":"operator.ist@demo.local","password":"Demo123!"}'
# -> { accessToken, refreshToken, expiresIn: 900, user: { id, email, displayName, role } }

curl -s http://localhost:8080/api/me -H "authorization: Bearer <accessToken>"
```

| Endpoint | Notes |
| --- | --- |
| `POST /api/auth/login` | 401 with the same message for unknown email, wrong password and locked-out account. Account locks for 5 min after 5 failures. **Rate limit: 10 requests/min per client IP**, then `429` with `Retry-After`. |
| `POST /api/auth/refresh` | `{refreshToken}`. Returns a new token pair; the old refresh token is revoked. Presenting an already-used token revokes **all** of that user's refresh tokens (all devices must log in again). |
| `POST /api/auth/logout` | Bearer token + `{refreshToken}`. Revokes that refresh token. Always `204`. |
| `GET /api/me` | User, role and visible fleets, read from the database on every request. |

Authorization is decided by the backend's Access module from the role and fleet assignments **in the database**;
the `role` claim in the JWT is informational only.

**Rate limit caveat (Docker NAT):** the limit is per client IP as seen by the API. With Docker Desktop port
forwarding, requests from different phones can arrive from the same internal IP and share one budget. In a real
deployment behind a reverse proxy, the proxy's `X-Forwarded-For` would have to be trusted (not done here).

## REST API

All endpoints need `Authorization: Bearer <accessToken>`. Errors are `application/problem+json`.

| Endpoint | Viewer | Operator | Admin | Notes |
| --- | --- | --- | --- | --- |
| `GET /api/fleets` | own fleets | own fleets | all | `[{id, name}]` |
| `GET /api/vehicles?fleetId=&status=&connectivity=` | summary | full | full, all fleets | Sorted by code. Unknown/invisible `fleetId` gives `[]`. Bad `status`/`connectivity` gives 400. |
| `GET /api/vehicles/{id}` | summary | full | full | 404 if the vehicle does not exist **or** is not visible (identical bodies). |
| `GET /api/vehicles/{id}/track?from=&to=` | 403 | ✓ | ✓ | ISO 8601. Default: last 60 min. Max window 24 h (else 400). At most 5,000 points; if more, the **newest** 5,000, ascending, `truncated: true`. |
| `GET /api/vehicles/{id}/events?limit=` | 403 | ✓ | ✓ | Newest first. `limit` 1–200, default 50. |
| `GET /api/admin/users` | 403 | 403 | ✓ | Users with role, assigned fleets, `lockedOut`. |
| `PUT /api/admin/users/{id}/fleets` | 403 | 403 | ✓ | `{fleetIds: [...]}` replaces the assignments; applies on the user's next request. |
| `POST /api/admin/vehicles` | 403 | 403 | ✓ | `{code, name, fleetId}`. Code `^[A-Z0-9-]{3,32}$` (used in MQTT topics). 409 if the code exists. Starts `Offline`, no data. |

For a single vehicle the order is: not visible gives **404**, visible but role too low gives **403**.

- **Summary** (Viewer): `id, code, name, type, fleetId, fleetName, status, connectivity, lat, lon, batteryPct, lastSeenAt, lastTelemetryAt`
- **Full** (Operator, Admin): summary + `altitudeM, speedMps, headingDeg, extra`. A Viewer's JSON does not contain these keys at all.
- Before a vehicle's first telemetry, `status`, `lat`, `lon`, `batteryPct`, `lastSeenAt`, `lastTelemetryAt` are `null`.

## Mobile app

_TODO (Phase 5)_

## Troubleshooting

- **`Bind for 0.0.0.0:5432 failed: port is already allocated`**: another Postgres is running on the host.
  Set `POSTGRES_HOST_PORT=5433` (or any free port) in `.env`. The same applies to `MQTT_HOST_PORT` and `API_PORT`.
- **`required variable ... is missing a value`**: `.env` is missing or incomplete. Run `cp .env.example .env`.
- **`Failed executing DbCommand ... FROM "__EFMigrationsHistory"` on the very first start**: harmless. EF checks the
  migrations history table before it exists, then creates it and applies the migrations.
- **API exits at startup with `JwtOptions` validation errors**: `Jwt__SigningKey` is missing or shorter than 32 characters.
