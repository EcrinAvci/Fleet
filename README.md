# FleetMonitor

Backend service and Android app that let an operations team monitor remote vehicles (drones):
registered vehicles, operational status, location, live telemetry and history, with access
restricted per fleet and role.

> Status: Phase 4 (realtime). Sections marked _TODO_ are filled in by later phases.

## Architecture (short)

- **Backend**: ASP.NET Core (.NET 10) modular monolith, PostgreSQL via EF Core (migrations applied at startup).
- **Auth**: ASP.NET Core Identity (password hashing, lockout) + own JWT access tokens (15 min) and rotating refresh tokens (7 days, stored hashed).
- **Vehicles → backend**: MQTT 5 (Eclipse Mosquitto), QoS 1. The API subscribes with MQTTnet using a persistent session and acknowledges each message only after it is committed to PostgreSQL (at-least-once, duplicates removed by `seq`).
- **Backend → app**: SignalR hub `/hubs/vehicles`; the server puts each connection in its fleet groups (summary or full payloads) and pushes every state and connectivity change.
- **Mobile**: bare React Native (TypeScript), Android APK. _TODO (Phase 5)_
- **Simulator**: .NET console app that plays the role of the drones (one MQTT client and Last Will per drone).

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
| `SIM_INTERVAL_MS` | Telemetry interval per drone (default `1000`) |
| `SIM_RANDOM_SEED` | Seed for routes and outages, for reproducible demos (default `42`) |
| `SIM_DROP_EVERY_SECONDS`, `SIM_SILENCE_EVERY_SECONDS`, `SIM_OUTAGE_SECONDS` | Every *drop* seconds one drone loses its connection (the broker publishes its Last Will); every *silence* seconds one drone stays connected but sends nothing; each outage lasts *outage* seconds. `0` disables that kind of outage |

The API's broker settings (`Mqtt__Host`, `Mqtt__Username`, `Mqtt__Password`) are set by `docker-compose.yml` from the
variables above.

Other settings have defaults in `backend/src/FleetMonitor.Api/appsettings.json` and can be overridden the same way
(`Jwt__AccessTokenMinutes`, `Jwt__RefreshTokenDays`, `LoginRateLimit__PermitLimit`, `LoginRateLimit__WindowSeconds`).

## Run

```sh
docker compose up --build
curl http://localhost:8080/api/health     # -> 200 "Healthy" (503 if the database is unreachable)
```

This starts PostgreSQL, Mosquitto, the API and the simulator. Within a few seconds the six demo drones send
telemetry once per second; `vehicle_states` changes every second:

```sh
docker compose exec postgres psql -U fleetmonitor -d fleetmonitor \
  -c "select v.code, s.status, s.connectivity, s.battery_pct, s.last_telemetry_at from vehicle_states s join vehicles v on v.id = s.vehicle_id order by 1"
```

`/api/health` reports `Degraded` (still HTTP 200) while the API is not connected to the broker, and `Unhealthy` (503)
when the database is unreachable. The OpenAPI document is at `http://localhost:8080/openapi/v1.json`.

Data is kept in the `postgres-data` volume, so it survives restarts. `docker compose down -v` wipes it.

### What happens when things fail

| Situation | Behaviour |
| --- | --- |
| API stopped or restarting | The broker keeps the API's persistent session and queues the telemetry (up to 20,000 messages, about 55 min at 6 msg/s). On restart the backlog is applied in order; nothing is lost and the latest state never goes backwards. |
| API crashes after storing a message but before acknowledging it | The broker redelivers it; the unique (`vehicle_id`, `seq`) index makes the second copy a no-op. |
| Database briefly unreachable | The message is retried with backoff and not acknowledged; the broker holds the rest. |
| Broker unreachable | The API reconnects with exponential backoff (up to 30 s) and resubscribes; health is `Degraded` meanwhile. |
| Drone disconnects abruptly | The broker publishes its Last Will; the vehicle is marked `Offline` immediately with a `WentOffline` event. |
| Message out of order (older `ts`) | Stored in history only; the latest state is not overwritten. |
| Broker crashes | Mosquitto writes its state, including messages queued for the API's session, to disk every 60 s (`autosave_interval`). A crash loses at most about the last minute of queued messages; a normal broker restart loses nothing. |
| Invalid payload or unknown vehicle code | Logged and dropped (acknowledged, since a retry would never succeed). |

`seq` must never repeat for a vehicle. The simulator starts each drone's `seq` at the current Unix time in
milliseconds, so a restarted simulator continues above the stored values. A real device would persist a boot counter
and send `seq = bootCounter << 32 | messageCounter`.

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
| `GET /api/vehicles/{id}/events?limit=` | 403 | ✓ | ✓ | Newest first. `limit` 1–200, default 50. `occurredAt` is vehicle time for `StatusChanged` and server time for `CameOnline`/`WentOffline`; `receivedAt` is always server time. |
| `GET /api/admin/users` | 403 | 403 | ✓ | Users with role, assigned fleets, `lockedOut`. |
| `PUT /api/admin/users/{id}/fleets` | 403 | 403 | ✓ | `{fleetIds: [...]}` replaces the assignments; applies on the user's next request. |
| `POST /api/admin/vehicles` | 403 | 403 | ✓ | `{code, name, fleetId}`. Code `^[A-Z0-9-]{3,32}$` (used in MQTT topics). 409 if the code exists. Starts `Offline`, no data. |

For a single vehicle the order is: not visible gives **404**, visible but role too low gives **403**.

- **Summary** (Viewer): `id, code, name, type, fleetId, fleetName, status, connectivity, lat, lon, batteryPct, lastSeenAt, lastTelemetryAt, version`
- **Full** (Operator, Admin): summary + `altitudeM, speedMps, headingDeg, extra`. A Viewer's JSON does not contain these keys at all.
- `version` increases with every change to the vehicle's state (telemetry, Last Will, offline monitor). Clients keep the highest version they have seen per vehicle and ignore anything older, whether it comes from REST or SignalR.
- Before a vehicle's first telemetry, `status`, `lat`, `lon`, `batteryPct`, `lastSeenAt`, `lastTelemetryAt` are `null`.

## Realtime (SignalR)

Hub: `ws://<host>:8080/hubs/vehicles` (negotiate over HTTP first, as the SignalR clients do). Authenticate with the
access token in the `access_token` query string (`accessTokenFactory` in the clients); this is accepted for `/hubs/*`
only, REST needs the `Authorization` header.

| Server → client | Payload | When |
| --- | --- | --- |
| `Subscribed` | `{fleets: [{id, name}], shape: "summary" \| "full"}` | Once, after the server has put the connection in its groups |
| `VehicleUpdated` | Exactly the REST vehicle DTO: summary for Viewers, full for Operators/Admins | Newer telemetry was applied |
| `ConnectivityChanged` | `{vehicleId, connectivity, lastSeenAt, version}` | Last Will, offline monitor, or a vehicle coming back online with an old message |

- **The server decides the groups** (`fleet:{id}:summary` / `fleet:{id}:full`) from the database through the Access
  module. The hub has no client-callable methods.
- **Access changes apply at once**: when an admin changes a user's fleets, that user's open connections are closed by
  the server; the client reconnects and gets the new groups.
- **Token expiry**: a connection is closed when its access token expires (15 min); the client reconnects with a fresh
  token.
- **Offline detection**: immediately on a Last Will, and by a background check every 10 s that marks vehicles silent for
  more than 60 s as `Offline` (`Realtime__OfflineCheckIntervalSeconds`, `Realtime__OfflineAfterSeconds`).
- Broadcasting runs on its own queue, so slow clients never slow down ingest. Each send waits at most 2 s for a client
  that has stopped reading, then moves on. A missed update is not retried; clients fetch the REST snapshot on every
  (re)connect and then apply updates.

## Mobile app

Bare React Native 0.87 (TypeScript, New Architecture), Android only. Code in [`mobile/`](mobile/).

**Status: 5c** — login (server URL, email, password) with refresh-token rotation; Map, Vehicles and Profile tabs;
vehicle detail; live updates over SignalR with a connection banner (`Live` / `Reconnecting…` /
`Offline – data from 2 min ago`). The live connection runs only while the app is in the foreground; coming back
reconnects and reloads the snapshot.

### Connect the phone to the API

The phone must reach the laptop that runs `docker compose`:

1. Phone and laptop on the same Wi-Fi.
2. Find the laptop's LAN IP: macOS `ipconfig getifaddr en0`, Linux `hostname -I`, Windows `ipconfig` (IPv4 address).
3. Check from the phone's browser: `http://<LAN-IP>:8080/api/health` should show `Healthy`.
   If not, allow incoming connections for Docker in the laptop's firewall.
4. In the app, enter `<LAN-IP>:8080` as the server (it is remembered).

The app uses plain HTTP on the LAN (`network_security_config.xml` allows cleartext for any host). This is for the local
demo only: tokens travel unencrypted over the Wi-Fi.

### Run

Prerequisites: Node 22 LTS, JDK 17, Android SDK (`ANDROID_HOME` set; Gradle downloads missing platforms/NDK).

```sh
cd mobile
npm install
npm test

# Standalone APK (JavaScript bundled, signed with the debug keystore; installs on any phone):
cd android && ./gradlew assembleRelease
adb install -r app/build/outputs/apk/release/app-release.apk

# Or development mode with live reload (phone connected via USB, USB debugging on):
npm start            # terminal 1: Metro
npm run android      # terminal 2
```

The APK contains `arm64-v8a` (every current phone, emulators on Apple Silicon) and `x86_64` (emulators on Intel/AMD)
and is about **64 MB** (5a: 66.9 MB). A phone-only build is about 37 MB: `./gradlew assembleRelease -PreactNativeArchitectures=arm64-v8a`.

On an emulator the server is `10.0.2.2:8080` (the emulator's alias for the host machine).

## Known limitations

- **Strict refresh-token reuse detection can log a user out everywhere.** The backend treats a second use of a
  rotated refresh token as theft and revokes all of that user's tokens. The price of that strictness: if the app
  is killed after the server has rotated the token but before the new one is saved in the Keychain, the next start
  sends the old token, and every session of that user ends (they simply log in again). The window is a few
  milliseconds. A grace period for the previous token would close it but weaken theft detection; we chose strict.
- **The track on the detail screen is a snapshot.** It is loaded when the screen opens (and with "Refresh history");
  the vehicle's current position on it is live, the line does not grow by itself.
- **A vehicle registered while the app is open appears on the next reconnect** (pushes for unknown vehicles are
  ignored; the snapshot brings them). Bringing the app to the foreground again is enough.
- **A role change keeps the old payload shape until the vehicle's next update** (the merge rule only accepts a
  higher `version`). In practice the next telemetry, about a second later, fixes it.

## Troubleshooting

- **`Bind for 0.0.0.0:5432 failed: port is already allocated`**: another Postgres is running on the host.
  Set `POSTGRES_HOST_PORT=5433` (or any free port) in `.env`. The same applies to `MQTT_HOST_PORT` and `API_PORT`.
- **`required variable ... is missing a value`**: `.env` is missing or incomplete. Run `cp .env.example .env`.
- **`Failed executing DbCommand ... FROM "__EFMigrationsHistory"` on the very first start**: harmless. EF checks the
  migrations history table before it exists, then creates it and applies the migrations.
- **`Storing keys in a directory '/home/app/.aspnet/DataProtection-Keys' ...` warning**: harmless here; the API does
  not use cookies or other data-protection features.
- **`/api/health` says `Degraded`**: the API is not connected to Mosquitto. Check `docker compose logs mosquitto api`
  and that `MQTT_BACKEND_USERNAME` / `MQTT_BACKEND_PASSWORD` match in `.env`.
- **No telemetry arrives**: `docker compose logs simulator` should show six "connected" lines; `docker compose logs api`
  shows `Rejected message ...` with the reason for any message that fails validation.
- **API exits at startup with `JwtOptions` validation errors**: `Jwt__SigningKey` is missing or shorter than 32 characters.
