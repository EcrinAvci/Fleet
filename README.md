# FleetMonitor

[![CI](https://github.com/EcrinAvci/Fleet/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/EcrinAvci/Fleet/actions/workflows/ci.yml)

Türkçe: [README.tr.md](README.tr.md)

Backend service and Android app that let an operations team monitor remote vehicles (drones):
registered vehicles, operational status, location, live telemetry and history, with access
restricted per fleet and role.

Technical decisions, assumptions and trade-offs: [docs/TECHNICAL_DECISIONS.md](docs/TECHNICAL_DECISIONS.md).

## Demo video

[Watch the demo (3:21)](https://drive.google.com/file/d/1LNlEy3jnZMnGWtuvf8GgpwQdoHA-cdHB/view?usp=sharing)

Recorded on a physical Android phone, without narration. Steps marked "on the Mac" were run in a terminal during the recording.

| Time | What happens |
| --- | --- |
| 0:00 | Sign in as `operator.all` (Operator, both fleets). Six drones move live on the map across Istanbul and Ankara. |
| 1:07 | On the Mac: `docker compose stop simulator`. Every drone turns grey (offline). |
| 1:20 | On the Mac: `docker compose start simulator`. The drones come back online. |
| 1:35 | On the Mac: `docker compose restart api`. The banner shows "Reconnecting…", then "Live"; no data is lost. |
| 1:45 | Airplane mode on the phone: the banner shows "Offline – data from … ago", then returns to "Live" once the connection is back. |
| 2:47 | Sign in as `viewer.ank` (Viewer, Ankara only). Only the three Ankara drones are visible, and the detail screen has no telemetry, track or events. |
| 3:12 | The app is closed and reopened: the session is restored without signing in again. |

## Screenshots

Frames from the demo video: `operator.all` (Operator, both fleets) in the first three, `viewer.ank` (Viewer, Ankara
only) in the last two.

| Operator map | Simulator stopped | Phone offline | Viewer map | Viewer detail |
| --- | --- | --- | --- | --- |
| <img src="docs/screenshots/01-operator-map.png" width="160" alt="Operator map"> | <img src="docs/screenshots/02-drones-offline.png" width="160" alt="Drones offline"> | <img src="docs/screenshots/03-offline-banner.png" width="160" alt="Offline banner"> | <img src="docs/screenshots/04-viewer-map.png" width="160" alt="Viewer map"> | <img src="docs/screenshots/05-viewer-detail.png" width="160" alt="Viewer detail"> |
| Zoomed in on Ankara: its three drones coloured by status (Active, Charging, Offline in grey). | Every drone turns grey (offline). | The banner shows the age of the data. | Only the three Ankara drones. | Summary only: no telemetry, track or events. |

## Quick start

```sh
./setup.sh                           # creates .env from .env.example with a random JWT key and passwords
docker compose up --build -d         # postgres, mosquitto, api, simulator
curl http://localhost:8080/api/health    # -> Healthy
```

Then install the Android app ([Mobile app](#mobile-app)), enter `<laptop LAN IP>:8080` as the server and sign in
with a [seed user](#seed-users-demo-only-seed__enabledtrue), e.g. `operator.ist@demo.local` / `Demo123!`.

## Architecture (short)

- **Backend**: ASP.NET Core (.NET 10) modular monolith, PostgreSQL via EF Core (migrations applied at startup).
- **Auth**: ASP.NET Core Identity (password hashing, lockout) + own JWT access tokens (15 min) and rotating refresh tokens (7 days, stored hashed).
- **Vehicles → backend**: MQTT 5 (Eclipse Mosquitto), QoS 1. The API subscribes with MQTTnet using a persistent session and acknowledges each message only after it is committed to PostgreSQL (at-least-once, duplicates removed by `seq`).
- **Backend → app**: SignalR hub `/hubs/vehicles`; the server puts each connection in its fleet groups (summary or full payloads) and pushes every state and connectivity change.
- **Mobile**: bare React Native (TypeScript), Android APK. REST snapshot plus SignalR pushes, merged by a per-vehicle
  `version`; MapLibre with OpenStreetMap tiles.
- **Simulator**: .NET console app that plays the role of the drones (one MQTT client and Last Will per drone).

![System architecture](docs/architecture.png)

```
 simulator ──MQTT (QoS 1)──► mosquitto ──► API ──EF Core──► PostgreSQL
 (6 drones,                              │  modules: Auth, Access, Vehicles,
  Last Will each)                        │  Ingest, Realtime, Admin
                                         ├──REST /api/*──────────► Android app
                                         └──SignalR /hubs/vehicles─►  (snapshot + live pushes)
```

Repository layout: `backend/` (API and tests), `simulator/`, `mobile/`, `infra/mosquitto/` (broker config),
`docker-compose.yml`, `.env.example`, `docs/`.

## Prerequisites

| Tool | Version used | Needed for |
| --- | --- | --- |
| Docker Desktop (or Docker Engine) with Compose v2 | 29.x, Compose 5.x | Running the stack; backend tests (Testcontainers) |
| .NET SDK | 10.0 | Backend tests, running the API outside Docker |
| Node.js | 22 LTS (≥ 22.11) | Mobile app: install, tests, JavaScript bundle |
| JDK | 17 | Building the APK |
| Android SDK | platform 37, build-tools, NDK (Gradle downloads missing parts) | Building the APK; `adb` to install it |

Only Docker is needed to run the backend and the simulator. Give Docker at least ~4 GB of free disk space: the
first build pulls the .NET SDK image.

## Configuration

All configuration comes from environment variables. `docker compose` reads them from `.env`:

```sh
./setup.sh    # creates .env from .env.example with a random Jwt__SigningKey and passwords (macOS and Linux)
```

A new `.env` gets a random `Jwt__SigningKey`, `POSTGRES_PASSWORD`, `MQTT_BACKEND_PASSWORD` and
`MQTT_SIMULATOR_PASSWORD`. `setup.sh` is safe to run again: it keeps an existing `.env` and only replaces a
`Jwt__SigningKey` that is still the placeholder. It never changes the passwords in an existing `.env`, because
PostgreSQL keeps the password it was first started with in its volume. Without the script: `cp .env.example .env` and
set `Jwt__SigningKey` yourself (e.g. `openssl rand -hex 32`). The API refuses to start with the placeholder key,
because anyone could sign tokens with a published key. The placeholder passwords from `.env.example` work too, but only
for a local demo.

| Variable | Purpose |
| --- | --- |
| `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD` | Database name and credentials |
| `MQTT_BACKEND_USERNAME` / `_PASSWORD` | Broker user for the API (read `vehicles/#`) |
| `MQTT_SIMULATOR_USERNAME` / `_PASSWORD` | Broker user for the simulator (write `vehicles/#`) |
| `ASPNETCORE_ENVIRONMENT` | `Production` by default (no stack traces in error responses) |
| `API_PORT` | Host port for the API (default `8080`, reachable on the LAN) |
| `POSTGRES_HOST_PORT`, `MQTT_HOST_PORT` | Host ports for Postgres / Mosquitto (bound to `127.0.0.1` only) |
| `Jwt__SigningKey` | HMAC-SHA256 key for access tokens, at least 32 characters; `./setup.sh` generates one. The API refuses to start without it or with the `.env.example` placeholder |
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
| Database not up yet when the API starts (e.g. after Docker restarts) | The API retries for up to 60 s with backoff (`Database__StartupRetrySeconds`), then exits with code 1 and Docker restarts it (`restart: unless-stopped` on every service). |
| Drone disconnects abruptly | The broker publishes its Last Will; the vehicle is marked `Offline` immediately with a `WentOffline` event. |
| Message out of order (older `ts`) | Stored in history only; the latest state is not overwritten. |
| Broker crashes | Mosquitto writes its state, including messages queued for the API's session, to disk every 60 s (`autosave_interval`). A crash loses at most about the last minute of queued messages; a normal broker restart loses nothing. |
| Invalid payload or unknown vehicle code | Logged and dropped (acknowledged, since a retry would never succeed). |

`seq` must never repeat for a vehicle. The simulator starts each drone's `seq` at the current Unix time in
milliseconds, so a restarted simulator continues above the stored values. A real device would persist a boot counter
and send `seq = bootCounter << 32 | messageCounter`.

## Tests

157 backend tests and 76 mobile tests.

- **Backend** (xUnit): integration tests. A run starts a throwaway PostgreSQL container through Testcontainers and
  boots the real API in memory (`WebApplicationFactory`) against it, with migrations and seed. The realtime tests
  connect a real SignalR `HubConnection` to that API, and one smoke test publishes through a real Mosquitto
  container. Tests create JWTs directly instead of logging in. 151 tests need Docker; the other 6 (signing key
  check, startup retry) are plain unit tests.
- **Mobile** (Jest): unit tests of the app logic and its HTTP and realtime clients, with fakes in place of the
  network and the SignalR connection. No device or emulator needed.

### Where the tests are

Backend: [`backend/tests/FleetMonitor.Api.Tests/`](backend/tests/FleetMonitor.Api.Tests/) (157 tests), one folder per module:

- [`Auth/`](backend/tests/FleetMonitor.Api.Tests/Auth/) (30): login, lockout, rate limit, timing of failure paths, refresh tokens, `/me`, refusal of the placeholder signing key.
- [`Admin/`](backend/tests/FleetMonitor.Api.Tests/Admin/) (16): admin endpoints.
- [`Vehicles/`](backend/tests/FleetMonitor.Api.Tests/Vehicles/) (41): vehicle list, detail, track, events and fleets, including the 404/403 access rules and the role-shaped DTOs.
- [`Ingest/`](backend/tests/FleetMonitor.Api.Tests/Ingest/) (31): `IngestHandler` rules (30) and the smoke test through a real Mosquitto container (1).
- [`Realtime/`](backend/tests/FleetMonitor.Api.Tests/Realtime/) (21): SignalR hub groups (15), offline monitor (5), broadcaster (1).
- [`Infrastructure/`](backend/tests/FleetMonitor.Api.Tests/Infrastructure/) (no tests): shared test setup: the PostgreSQL container and the in-memory API, JWT generation, the seeded users, a SignalR test client.

Directly in the folder (18): HTTP basics (7), logging (4), database startup retry (3), health check (2), seed (2).

Mobile (76 tests): the Jest tests sit in `__tests__` folders next to the code they test:

- [`mobile/src/api/__tests__/apiClient.test.ts`](mobile/src/api/__tests__/apiClient.test.ts) (3): HTTP client: bearer token, `ProblemDetails` errors, network errors.
- [`mobile/src/auth/__tests__/authSession.test.ts`](mobile/src/auth/__tests__/authSession.test.ts) (10): refresh de-duplication (parallel 401s share one refresh), refresh token rotation, end of the session.
- [`mobile/src/config/__tests__/serverUrl.test.ts`](mobile/src/config/__tests__/serverUrl.test.ts) (10): normalising the server URL typed on the login screen.
- [`mobile/src/realtime/__tests__/hubAuthFailure.test.ts`](mobile/src/realtime/__tests__/hubAuthFailure.test.ts) (3): recovery from a rejected hub token.
- [`mobile/src/realtime/__tests__/realtimeClient.test.ts`](mobile/src/realtime/__tests__/realtimeClient.test.ts) (11): realtime connection loop: snapshot on `Subscribed`, reconnect backoff, stop/background.
- [`mobile/src/vehicles/__tests__/format.test.ts`](mobile/src/vehicles/__tests__/format.test.ts) (14): relative "last seen", banner text, clock time.
- [`mobile/src/vehicles/__tests__/mapData.test.ts`](mobile/src/vehicles/__tests__/mapData.test.ts) (14): marker colours, map features, map bounds.
- [`mobile/src/vehicles/__tests__/merge.test.ts`](mobile/src/vehicles/__tests__/merge.test.ts) (11): merge of snapshots and pushes (ordering, unknown vehicle, connectivity change).

### Run them

```sh
dotnet test backend/          # needs Docker running: the tests start a throwaway PostgreSQL container (~30 s)
cd mobile && npm ci && npm test   # Jest, no device needed (~10 s)
```

A full run ends with `Passed!  - Failed:     0, Passed:   157` (backend) and `Tests:       76 passed, 76 total`
(mobile). To run one backend test class or one Jest file:

```sh
dotnet test backend/ --filter "FullyQualifiedName~FleetMonitor.Api.Tests.Realtime.VehicleHubTests"
cd mobile && npm test -- src/vehicles/__tests__/merge.test.ts
```

A passing run ends with:

```text
Passed!  - Failed:     0, Passed:    15, Skipped:     0, Total:    15, Duration: 6 s - FleetMonitor.Api.Tests.dll (net10.0)
```

```text
Test Suites: 1 passed, 1 total
Tests:       11 passed, 11 total
```

### What they cover

- **Auth**: login success and failure, lockout, rate limit, timing of failure paths, refresh rotation, reuse of a
  revoked refresh token revokes all of the user's tokens.
- **Access and REST**: an Ankara viewer gets 404 for an Istanbul vehicle and lists only Ankara; viewer gets 403 on
  track and events; viewer JSON has no full-telemetry keys; admin sees everything; admin endpoints.
- **Ingest** (on `IngestHandler` directly, plus one smoke test through a real Mosquitto container): out-of-order
  message only goes to history, duplicate `seq` ignored, invalid payload rejected, unknown vehicle ignored, status
  change writes an event.
- **Realtime**: an Ankara viewer's connection receives no Istanbul updates and only summary payloads; connections
  close on token expiry and after a fleet change; offline monitor marks a silent vehicle `Offline` and the next
  message brings it back.
- **Operations**: no password, token or token hash ever reaches the logs; startup retry window.

Mobile (Jest): version merge for snapshots and pushes, refresh de-duplication (parallel 401s share one refresh),
API client, realtime connection loop (snapshot on `Subscribed`, reconnect backoff, stop/background, recovery from a
rejected hub token), map data and formatting.

I checked the key tests by breaking the code on purpose, confirming that they fail, and restoring the code. Putting
every hub connection in the `:full` group fails `Ankara_viewer_receives_nothing_from_Istanbul_and_only_summary_payloads`.
Removing `ON CONFLICT (vehicle_id, seq) DO NOTHING` from the telemetry insert fails `Duplicate_seq_is_ignored`.
Treating every message as newer fails `Out_of_order_message_is_stored_in_history_but_does_not_overwrite_the_state`
and two other late-message tests. In the app, accepting an equal `version` in the merge fails "ignores an older or
equal version and returns the same object".

### Common failures

- **Docker is not running**: the backend tests fail with
  `Docker is either not running or misconfigured. Please ensure that Docker is running and that the endpoint is properly configured.`
  Start Docker Desktop (or the Docker daemon) and run the tests again.
- **The first run is slow**: Testcontainers pulls `postgres:17` (about 0.7 GB on disk), `eclipse-mosquitto:2.1.4-alpine`
  and `testcontainers/ryuk` once; later runs reuse them. It needs internet access and free disk space for Docker. To
  pull the images beforehand:

```sh
docker pull postgres:17 && docker pull eclipse-mosquitto:2.1.4-alpine
```

## Backend development without Docker for the API

```sh
docker compose up -d postgres mosquitto
export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=fleetmonitor;Username=fleetmonitor;Password=$(grep '^POSTGRES_PASSWORD=' .env | cut -d= -f2-)"
export Jwt__SigningKey="local-dev-signing-key-at-least-32-characters" Seed__Enabled=true
dotnet run --project backend/src/FleetMonitor.Api

# New migration. The connection string only has to be set; port 1 makes sure EF cannot reach a real database.
dotnet tool restore
ConnectionStrings__Postgres="Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x" \
  dotnet ef migrations add <Name> --project backend/src/FleetMonitor.Api --output-dir Infrastructure/Persistence/Migrations
```

## Logs

```sh
docker compose logs -f api
```

Outside Development the API writes one JSON object per line (built-in JSON console formatter) with its scopes:
every line of an HTTP request carries `TraceId` (also returned to clients as the `X-Trace-Id` header), and every
line written while an MQTT message is processed carries `VehicleCode`. Development uses the readable text format.
Passwords, access tokens, refresh tokens and token hashes are never logged; a test enforces this.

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

Hub: `ws://<host>:8080/hubs/vehicles` (with or without the negotiate step; the Android app connects directly over
WebSockets). Authenticate with the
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

**Download:** [FleetMonitor-v1.0.apk](https://github.com/EcrinAvci/Fleet/releases/download/v1.0/FleetMonitor-v1.0.apk) (about 67 MB) from the [v1.0 release](https://github.com/EcrinAvci/Fleet/releases/tag/v1.0). Install
it as described below (`adb install -r FleetMonitor-v1.0.apk`, or open the file on the phone), or build it yourself.

Features: login (server URL, email, password) with refresh-token rotation; Map, Vehicles and Profile tabs;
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
npm ci
npm test

# Standalone APK (JavaScript bundled, signed with the debug keystore; installs on any phone):
cd android && ./gradlew assembleRelease
adb install -r app/build/outputs/apk/release/app-release.apk

# Or development mode with live reload (phone connected via USB, USB debugging on):
npm start            # terminal 1: Metro
npm run android      # terminal 2
```

The APK contains `arm64-v8a` (every current phone, emulators on Apple Silicon) and `x86_64` (emulators on Intel/AMD)
and is about **67 MB**. A phone-only build is about 39 MB: `./gradlew assembleRelease -PreactNativeArchitectures=arm64-v8a`.

On an emulator the server is `10.0.2.2:8080` (the emulator's alias for the host machine).

## Known limitations

- **Strict refresh-token reuse detection can log a user out everywhere.** The backend treats a second use of a
  rotated refresh token as theft and revokes all of that user's tokens. The price of that strictness: if the app
  is killed after the server has rotated the token but before the new one is saved in the Keychain, the next start
  sends the old token, and every session of that user ends (they simply log in again). The window is a few
  milliseconds. A grace period for the previous token would close it but weaken theft detection; I chose strict.
- **The detail track grows only while the screen is open.** It is loaded once (the last 60 minutes) and then
  extended with every live position, up to 5,000 points (the API's limit); positions received while the screen was
  closed come back with the next load.
- **A role change keeps the old payload shape until the vehicle's next update** (the merge rule only accepts a
  higher `version`). In practice the next telemetry, about a second later, fixes it.

## Troubleshooting

- **`Bind for 0.0.0.0:5432 failed: port is already allocated`**: another Postgres is running on the host.
  Set `POSTGRES_HOST_PORT=5433` (or any free port) in `.env`. The same applies to `MQTT_HOST_PORT` and `API_PORT`.
- **`required variable ... is missing a value`**: `.env` is missing or incomplete. Run `./setup.sh`.
- **`Failed executing DbCommand ... FROM "__EFMigrationsHistory"` on the very first start**: harmless. EF checks the
  migrations history table before it exists, then creates it and applies the migrations.
- **`Storing keys in a directory '/home/app/.aspnet/DataProtection-Keys' ...` warning**: harmless here; the API does
  not use cookies or other data-protection features.
- **`/api/health` says `Degraded`**: the API is not connected to Mosquitto. Check `docker compose logs mosquitto api`
  and that `MQTT_BACKEND_USERNAME` / `MQTT_BACKEND_PASSWORD` match in `.env`.
- **No telemetry arrives**: `docker compose logs simulator` should show six "connected" lines; `docker compose logs api`
  shows `Rejected message ...` with the reason for any message that fails validation.
- **API exits at startup with `Invalid configuration, exiting: ...`**: the message names the setting. For
  `Jwt:SigningKey is still the placeholder from .env.example`, run `./setup.sh` and `docker compose up -d api`; for a
  missing or short key, set `Jwt__SigningKey` to at least 32 characters.
- **API restarts in a loop with `Database initialization failed`**: PostgreSQL did not become reachable within 60 s.
  Check `docker compose ps` / `docker compose logs postgres` (a full disk is a common cause).
- **API logs `password authentication failed for user "fleetmonitor"`**: the `postgres-data` volume was created with
  another `POSTGRES_PASSWORD`, for example because `.env` was deleted and created again by `./setup.sh`. Put the old
  password back in `.env`, or start with an empty database: `docker compose down -v` (deletes all data).
- **App: "Cannot reach the server"**: open `http://<LAN-IP>:8080/api/health` in the phone's browser. If that fails,
  the phone is on another network, the IP changed, or the laptop's firewall blocks Docker. On an emulator use
  `10.0.2.2:8080`.
- **App banner stays on `Reconnecting…` / `Offline`** while REST works: the WebSocket to `/hubs/vehicles` is blocked
  (some proxies or guest Wi-Fi networks do this). The app retries for as long as it is in the foreground.
- **App: "Your session has ended"**: the refresh token was rejected (expired after 7 days, revoked, or used twice).
  Sign in again.
- **`adb install` fails with `INSTALL_FAILED_UPDATE_INCOMPATIBLE`**: an APK signed with another key is installed.
  Uninstall it first (`adb uninstall com.fleetmonitor`).

## Use of AI

This project was built with [Claude Code](https://claude.com/claude-code), phase by phase from
[CLAUDE.md](CLAUDE.md), the brief with the requirements and technical decisions. I reviewed, tested and approved every
phase before the next one started. CLAUDE.md is kept in the repository for transparency.
