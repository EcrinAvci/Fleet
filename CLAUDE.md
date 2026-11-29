# FleetMonitor: project brief for Claude Code

This is a take-home assignment: a backend service and a mobile app that let an operations team monitor remote vehicles (drones). I have **5 calendar days** and will be **interviewed on every line**, so:

- Build in the phases below. **Stop at the end of each phase**: summarize what you built, which files matter, and any decision you made that is not in this file. Wait for my review before the next phase.
- Prefer boring, readable code over clever code. If you are about to add a library, pattern or layer that is not listed here, **ask first**.
- If you must deviate from a decision in this file, say so explicitly at the end of the phase so I can update `docs/TECHNICAL_DECISIONS.md`.
- Run the tests before declaring a phase done. Commit at the end of each phase (after tests pass) with a clear message.
- Never commit secrets. Configuration comes from environment variables; `.env.example` holds placeholders.

## What the assignment requires (non-negotiable)

1. The mobile app talks to **our backend**. No hardcoded sample data shown as live data.
2. Data **survives a backend restart** (PostgreSQL).
3. Authentication and authorization, **enforced in the backend**, not only in the UI.
4. A working mechanism that **pushes changing vehicle data** to the app.
5. README with prerequisites, configuration and run instructions; tests with instructions; screenshots or video.
6. No over-engineering: anything complex must be justifiable.

## Decisions already made (do not change without asking)

| Area | Decision |
| --- | --- |
| Architecture | **Modular monolith**: one ASP.NET Core project, one folder per module, modules talk through interfaces in-process. No microservices. |
| Backend | **.NET 10** (LTS), ASP.NET Core **minimal APIs** grouped per module (`MapGroup`). |
| Database | **PostgreSQL** via **EF Core + Npgsql**. Migrations applied automatically at startup. Use `DbContext` directly: **no repository pattern, no MediatR, no AutoMapper, no CQRS**. |
| Auth | **ASP.NET Core Identity** (password hashing, lockout) + **own JWT**: access token 15 min, refresh token 7 days, stored **hashed**, **rotated** on every use. Reuse of a revoked refresh token revokes all of that user's tokens. Standard `JwtBearer` validation so an external IdP (Keycloak/Entra) could be swapped in by config. **No Keycloak.** |
| Vehicle → backend | **MQTT** via **Eclipse Mosquitto** broker; backend subscribes with **MQTTnet** (MQTT 5). QoS 1. |
| Backend → app | **SignalR** hub. The server decides group membership; clients never subscribe themselves. |
| Offline detection | Last Will message (immediate) **plus** a `BackgroundService` that runs every 10 s and marks vehicles offline after 60 s of silence. Both values configurable. |
| Mobile | **Bare React Native** (TypeScript), Android only, delivered as an **APK**. Maps: **MapLibre** (`@maplibre/maplibre-react-native`) with OpenStreetMap raster tiles (no API key). Live updates: `@microsoft/signalr`. Tokens: `react-native-keychain`. |
| Run | `./setup.sh` (creates `.env` with a random JWT key and random database and broker passwords; for an existing `.env` it only replaces a placeholder JWT key; the API refuses the `.env.example` placeholder key), then `docker compose up` starts postgres, mosquitto, api, simulator. |
| Time | UTC everywhere, `timestamptz` in the database, ISO 8601 on the wire. |

## Repository layout

```
/
├── CLAUDE.md
├── README.md
├── docs/TECHNICAL_DECISIONS.md      (I write this; do not overwrite)
├── docs/screenshots/
├── docker-compose.yml
├── .env.example
├── infra/mosquitto/                 (mosquitto.conf + entrypoint that builds the password file from env vars)
├── backend/
│   ├── FleetMonitor.sln
│   ├── src/FleetMonitor.Api/
│   │   ├── Modules/Auth/
│   │   ├── Modules/Access/          (the ONE place that decides who sees what)
│   │   ├── Modules/Vehicles/        (REST: vehicles, track, events)
│   │   ├── Modules/Ingest/          (MQTT subscriber, validation, persistence)
│   │   ├── Modules/Realtime/        (SignalR hub, broadcaster, offline monitor)
│   │   ├── Modules/Admin/
│   │   └── Infrastructure/Persistence/ (DbContext, entities, migrations, seed)
│   └── tests/FleetMonitor.Api.Tests/
├── simulator/FleetMonitor.Simulator/ (.NET console app)
└── mobile/                           (bare React Native, TypeScript)
```

## Domain and roles

- **Roles** (exactly one per user): `Viewer`, `Operator`, `Admin`.
- **Fleets**: users are assigned to fleets. `Admin` sees all fleets regardless of assignment.
- Fleet assignments are **read from the database on every request**, not put in the token, so removing an assignment takes effect immediately.
- **Every authorization decision goes through the Access module**, using the role and fleets **from the database** (looked up once per request and cached for that request). The `role` claim in the JWT is informational only: **no claim-based role policies anywhere** (`RequireRole`, `[Authorize(Roles=…)]`, `IsInRole`). Endpoints only require an authenticated user; the Access module decides the rest.

| Capability | Viewer | Operator | Admin |
| --- | --- | --- | --- |
| List / map vehicles of own fleets | ✓ | ✓ | ✓ (all fleets) |
| Summary fields: status, connectivity, position, battery, last seen | ✓ | ✓ | ✓ |
| Full telemetry: altitude, speed, heading, `extra` | – | ✓ | ✓ |
| Track history and status events | – | ✓ | ✓ |
| Admin endpoints | – | – | ✓ |

**Response rules:** a vehicle the user cannot see → **404** (do not reveal it exists). A visible vehicle but insufficient role for the feature → **403**. Errors as `ProblemDetails`, no stack traces outside Development.

**Operational status** (reported by the vehicle): `Active`, `Idle`, `Charging`, `Fault`, `Maintenance`.
**Connectivity** (derived by the backend): `Online`, `Offline`. Keep these two separate everywhere.

## Data model

| Table | Columns (key ones) | Notes |
| --- | --- | --- |
| Identity tables | `AppUser : IdentityUser<Guid>` + `DisplayName` | Roles via Identity roles. |
| `fleets` | `id`, `name` | |
| `user_fleets` | `user_id`, `fleet_id` | PK on both. |
| `vehicles` | `id` (uuid), `code` (unique, e.g. `DRN-IST-01`), `name`, `type` (`Drone`), `fleet_id`, `created_at` | `code` is used in MQTT topics. |
| `vehicle_states` | `vehicle_id` (PK), `status`, `connectivity`, `last_seen_at` (server receive time), `last_telemetry_at` (vehicle time), `lat`, `lon`, `altitude_m`, `battery_pct`, `speed_mps`, `heading_deg`, `extra` (jsonb), `updated_at`, `version` (bigint) | One row per vehicle: the latest state. **`version` is incremented by every write** to the row (ingest, Last Will, offline monitor), in the same statement / under the same row lock. It is the clients' merge key. |
| `telemetry` | `id` (bigserial), `vehicle_id`, `seq`, `recorded_at`, `received_at`, `lat`, `lon`, `altitude_m`, `battery_pct`, `speed_mps`, `heading_deg`, `status`, `extra` (jsonb) | **Unique (`vehicle_id`, `seq`)** for idempotency. Index (`vehicle_id`, `recorded_at` desc). |
| `vehicle_events` | `id`, `vehicle_id`, `type` (`StatusChanged`, `WentOffline`, `CameOnline`), `from_value`, `to_value`, `occurred_at`, `received_at` | Index (`vehicle_id`, `occurred_at` desc). `occurred_at`: **vehicle `ts` for `StatusChanged`** (a vehicle fact), **server time for `CameOnline`/`WentOffline`** (server facts). `received_at`: server processing time for every event. |
| `refresh_tokens` | `id`, `user_id`, `token_hash`, `expires_at`, `created_at`, `revoked_at`, `replaced_by_id` | |

## MQTT contract

- Telemetry topic: `vehicles/{code}/telemetry`, QoS 1.

```json
{
  "seq": 1042,
  "ts": "2026-11-25T11:42:07.123Z",
  "status": "Active",
  "lat": 41.0151, "lon": 28.9795,
  "altitudeM": 120.5, "batteryPct": 76.0,
  "speedMps": 12.3, "headingDeg": 270.0,
  "extra": { "motorTempC": 48.2 }
}
```

- Connection topic: `vehicles/{code}/connection`. The vehicle publishes `{"state":"online"}` after connecting and sets a **Last Will** of `{"state":"offline"}` on the same topic.
- Mosquitto: `allow_anonymous false`, two users from env vars: `backend` (subscribe) and `simulator` (publish). Per-vehicle credentials and ACLs are deliberately out of scope.
- **Backend MQTT session must be persistent** (Phase 3): fixed client id, `CleanStart = false` and a session expiry interval, so QoS 1 messages queued by the broker while the backend is down are delivered when it restarts. Broker persistence (`persistence true`) only helps together with this.

### Ingest rules

1. Ignore and log messages for unknown vehicle codes or malformed payloads. Validate: lat ∈ [-90, 90], lon ∈ [-180, 180], battery ∈ [0, 100], `ts` not more than 5 min in the future.
2. In **one transaction**:
   - `INSERT` into `telemetry` with `ON CONFLICT (vehicle_id, seq) DO NOTHING` (QoS 1 can deliver duplicates).
   - Update `vehicle_states` **only if `ts` is newer than `last_telemetry_at`** (use a conditional `UPDATE ... WHERE last_telemetry_at < @ts`, so it is safe under concurrency). Late messages go to history only.
   - Always set `last_seen_at = now()`. If the vehicle was `Offline`, set `Online` and write a `CameOnline` event.
   - If `status` changed, write a `StatusChanged` event.
3. **After commit**, hand the change to the Realtime module for broadcast.
4. Connection topic `offline` → mark `Offline` immediately, write `WentOffline`, broadcast.

### Ingest pipeline rules (Phase 3)

- **`seq` must never repeat across simulator restarts**, or every message after a restart hits the unique (`vehicle_id`, `seq`) index and is silently dropped as a duplicate. The simulator initialises each drone's `seq` to the **Unix time in milliseconds** at startup (`bigint`) and increments by 1 per message (safe while a drone sends fewer than 1,000 messages/s). Real-device equivalent: a persisted **boot counter** plus a per-boot sequence (`seq = bootCounter << 32 | counter`), so a reboot never reuses a number. Ordering of the latest state uses `ts`, never `seq`.
- **Manual acknowledgement**: `AutoAcknowledge = false`; the PUBACK is sent only **after the database transaction commits**. Together with `seq` de-duplication this gives at-least-once end to end. Messages that are invalid, for unknown vehicles or duplicates are acked (they will never succeed). Transient database errors are retried with backoff and **not** acked until they succeed; non-transient errors are logged, acked and dropped.
- **Own reconnect loop** with exponential backoff (no managed client in MQTTnet 5); **resubscribe after every reconnect**. `/api/health` reports the MQTT connection: `Degraded` (HTTP 200) while disconnected.
- **In-order processing**: the MQTT handler only writes to a **bounded `Channel` with a single consumer**; it never blocks the MQTT client. If the channel is full, log and drop (and ack, so the broker's in-flight slot is released). The channel can only fill if the broker sends more unacked messages than the client's MQTT 5 **Receive Maximum**, which is set to at most the channel capacity, so in practice the broker keeps the backlog in the persistent session instead.
- **`IVehicleChangePublisher`** (Realtime module) is called after commit; Phase 3 ships a no-op implementation, Phase 4 implements it with SignalR.
- Broker: `max_queued_messages` raised so a backend outage of several minutes is covered (Mosquitto's default of 1,000 is about 3 min at 6 msg/s). `autosave_interval 60`: a broker crash loses at most ~1 min of queued messages (default 30 min).
- One **broker smoke test** (Testcontainers Mosquitto) covers `MqttIngestService` end to end; all ingest rules are tested on `IngestHandler` directly.

## REST API (`/api`)

| Method | Path | Who | Notes |
| --- | --- | --- | --- |
| POST | `/auth/login` | anyone | `{email, password}` → `{accessToken, refreshToken, expiresIn, user}`. Rate limited: 10/min per client IP, `429` with `Retry-After`. Lockout after 5 failures; a locked-out account gets the same `401` as a wrong password. |
| POST | `/auth/refresh` | anyone | Rotation, reuse detection. |
| POST | `/auth/logout` | auth | Revokes the given refresh token. |
| GET | `/me` | auth | User, role, fleets. |
| GET | `/fleets` | auth | Visible fleets. |
| GET | `/vehicles?fleetId=&status=&connectivity=` | auth | Latest state, shaped by role (summary vs full DTO). |
| GET | `/vehicles/{id}` | auth | 404 if not visible. |
| GET | `/vehicles/{id}/track?from=&to=` | Operator+ | Default last 60 min, max window 24 h, at most 5,000 points, ordered ascending, `truncated` flag. |
| GET | `/vehicles/{id}/events?limit=` | Operator+ | Newest first, default 50. |
| GET | `/admin/users` | Admin | |
| PUT | `/admin/users/{id}/fleets` | Admin | Replace the user's fleet assignments. |
| POST | `/admin/vehicles` | Admin | Register a vehicle. |
| GET | `/health` | anyone | Full path `/api/health`. Checks DB connectivity: `200` healthy, `503` unreachable. |

## SignalR

- Hub: `/hubs/vehicles`. Token via `access_token` query string (configure `JwtBearerEvents.OnMessageReceived` for that path).
- On connect, the server resolves the user's role and fleets via the **Access module** and adds the connection to `fleet:{fleetId}:summary` (Viewer) or `fleet:{fleetId}:full` (Operator, Admin). Admin joins all fleets.
- Server → client: `VehicleUpdated(dto)` (summary or full DTO, matching the group) and `ConnectivityChanged({vehicleId, connectivity, lastSeenAt, version})`. Both DTOs and `ConnectivityChanged` carry `version`.
- **One shape for REST and realtime**: `VehicleUpdated` sends exactly the Phase 2 types `VehicleSummaryDto` (to `:summary` groups) and `VehicleFullDto` (to `:full` groups), built with the same `VehicleRow.ToSummary()` / `ToFull()` (`Modules/Vehicles/VehicleDtos.cs`). No separate realtime DTOs; the SignalR test asserts the Viewer payload has no full-telemetry keys, like the REST tests.
- Set `CloseOnAuthenticationExpiration = true` so connections close when the access token expires; the client reconnects with a fresh token. Covered by a test.
- `access_token` from the query string is accepted **only** for `/hubs/*` (REST requires the header). Query strings are not logged (`Microsoft.AspNetCore` log level `Warning`), so tokens do not end up in logs.
- **Fleet changes apply to open connections immediately** (no longer a known limitation): the hub tracks open connections per user; when `PUT /admin/users/{id}/fleets` changes a user's assignments, those connections are aborted server-side (`Context.Abort()`), and the client reconnects and is put in its new groups. Test: after a fleet is removed the connection is closed, and the reconnected connection receives nothing from that fleet.
- The hub has **no client-callable methods**: clients cannot join groups themselves.

### Broadcasting (Phase 4)

- `IVehicleChangePublisher` is implemented with `IHubContext<VehicleHub>`. **Publishing must never slow the ingest consumer noticeably**: `Publish*` only enqueues to a bounded in-memory queue (non-blocking; if full, log and drop); a single background sender loads the row (`SelectRows()`), builds both DTOs and sends them to the fleet's `:summary` and `:full` groups. Failures are logged, **never retried** (clients resync from REST on their next reconnect). Each group send has a **2 s timeout** (`Realtime:BroadcastSendTimeoutMs`), so a client that stops reading cannot hold up the broadcasts queued behind it; on timeout, log and move on.
- `ConnectivityChanged` goes to both groups of the fleet.

### Offline monitor (Phase 4)

- `BackgroundService` driven by `TimeProvider` (`FakeTimeProvider` in tests): every `Realtime:OfflineCheckIntervalSeconds` (10) it marks `Online` vehicles whose `last_seen_at` is older than `Realtime:OfflineAfterSeconds` (60) as `Offline`, writes `WentOffline` (server time), and publishes `ConnectivityChanged` after commit. Rows are locked (`FOR UPDATE`) so it cannot race with ingest; the next telemetry brings the vehicle back `Online` with `CameOnline`.

## Simulator

- .NET console app, configured by env vars: broker host, credentials, vehicle codes, interval (default 1 s), random seed (for reproducible demos).
- One MQTT client **per drone**, each with its own Last Will.
- Each drone flies a loop of waypoints around its fleet's city (Istanbul ~41.01, 28.98; Ankara ~39.93, 32.86).
- Behaviour: battery drains while `Active`; below 20 % → `Charging` until 100 % → `Idle` briefly → `Active`. Occasional `Fault` for ~30 s.
- Every few minutes one drone **drops its connection abruptly** for ~90 s (disconnect with reason "with Will Message" so the broker publishes the Last Will). Occasionally one drone **stays connected but goes silent** for ~90 s (caught by the offline monitor).
- `seq` increases monotonically per drone and starts at Unix time in ms (see Ingest pipeline rules), so it never repeats across restarts.

## Seed data (demo only, documented in README)

- Enabled by configuration `Seed__Enabled=true` (set in `.env.example`, marked demo only), **not** by the environment name, so compose can run as `Production`. Default: disabled.
- **Idempotent**: safe on every start. Creates what is missing (looked up by fleet name, vehicle code, user email) and never overwrites existing data, so admin changes to fleet assignments survive restarts.
- The three roles are ensured on every start regardless of `Seed__Enabled` (reference data).

- Fleets: `Istanbul`, `Ankara`. Vehicles: `DRN-IST-01..03`, `DRN-ANK-01..03`.
- Users (password `Demo123!`): `admin@demo.local` (Admin), `operator.ist@demo.local` (Operator, Istanbul), `viewer.ank@demo.local` (Viewer, Ankara), `operator.all@demo.local` (Operator, both fleets).

## Mobile app

- Login screen: **server URL** field (remembered in AsyncStorage), email, password. No backend address built into the APK.
- **Versions (5a)**: React Native **0.87.1** (New Architecture, the only option since 0.82), React Navigation 7 (native-stack), react-native-screens 4.30.1 (needs RN ≥ 0.84), safe-area-context 5.11.1, react-native-keychain 11.0.0 (needs RN ≥ 0.82 + New Arch), async-storage 3.1.1, @maplibre/maplibre-react-native 11.5.1 (New Arch only), zustand 5.1.0. All pinned exactly. ABIs: `arm64-v8a` and `x86_64`.
- Tabs: **Map** (markers coloured by status, grey when offline, tap → detail), **Vehicles** (list, filter by status/connectivity, relative "last seen"), **Profile** (user, role, fleets, logout).
- Vehicle detail: summary fields for everyone. Operator/Admin also see full telemetry, the track as a polyline on a small map, and the event list. Hide what the role cannot see, but **the backend is the source of truth**.
- Connection banner: `Live` / `Reconnecting…` / `Offline – data from 2 min ago`.
- Data flow: on start and **on every SignalR (re)connect**, fetch the REST snapshot, then apply SignalR deltas. Fetch the snapshot when **`Subscribed`** arrives, not right after `start()` resolves: SignalR finishes the handshake before the server has joined the groups, so an update in that gap would otherwise be missed.
- **One merge rule, for snapshot rows and pushes alike: apply an incoming vehicle (or `ConnectivityChanged`) only if its `version` is greater than the stored one.** Not `lastTelemetryAt`: it does not change on connectivity events, so a snapshot read just before an offline transition could arrive after the `ConnectivityChanged` push and wrongly revert the vehicle to Online. A `ConnectivityChanged` updates only `connectivity`, `lastSeenAt` and `version`. A `VehicleUpdated` for an unknown vehicle id **adds** it (the server only sends vehicles the user may see, and the DTO is complete); a `ConnectivityChanged` for an unknown id is ignored (not a complete vehicle). Keep this merge logic in a pure function so it is unit-tested.
- **No data yet**: until a vehicle sends its first telemetry, `status`, position (`lat`/`lon`), battery and `lastTelemetryAt` are `null` (connectivity is `Offline`). The app must handle this everywhere (no marker on the map, "No data yet" in list and detail), never crash or show 0 / (0, 0).
- SignalR handlers (`connection.on(...)`) must **not return a value** (use a block body): the JS client treats a returned value as a client result and logs an error. Messages: `Subscribed({fleets, shape})` once after the server joined the groups, then `VehicleUpdated` / `ConnectivityChanged`.
- Auth: access token in memory, refresh token in keychain. One HTTP wrapper that refreshes once on 401, with **concurrent refreshes de-duplicated**. SignalR `accessTokenFactory` uses the same source.
- **The de-duplication is critical, not an optimisation**: the backend treats a second use of the same refresh token as theft and revokes **all** of the user's tokens. Two parallel 401s that each call `/auth/refresh` with the same token would log the user out everywhere. All callers (HTTP wrapper and SignalR) must await one shared in-flight refresh promise. Covered by a Jest test.
- State: `zustand`. Navigation: React Navigation. Keep the dependency list short.
- Android: allow cleartext HTTP via `network_security_config` (local demo only; documented). Show OpenStreetMap attribution on maps.
- APK: `cd mobile/android && ./gradlew assembleRelease` signed with the debug keystore for the demo; document where the APK ends up.

## Tests

**Backend** (xUnit, `WebApplicationFactory`, **Testcontainers** PostgreSQL; tests generate JWTs directly):

- Auth: login success/failure; refresh rotation; reusing a revoked refresh token revokes all tokens.
- Access: Ankara viewer cannot see an Istanbul vehicle (404) and lists only Ankara; viewer gets 403 on track/events; viewer DTO has no full-telemetry fields; admin sees everything.
- **SignalR: an Ankara viewer's connection receives no Istanbul updates and only summary payloads.**
- Ingest: out-of-order message does not overwrite the latest state but is stored in history; duplicate `seq` ignored; invalid payload rejected; unknown vehicle ignored; status change writes an event. Test the ingest handler directly, not through a real broker.
- Offline monitor: silent vehicle becomes `Offline` with an event; next message brings it back `Online`.

**Mobile** (Jest): snapshot + delta merge by `version` (older snapshot after a newer push is ignored, unknown vehicle, connectivity change); token refresh de-duplication.

Command: `dotnet test backend/` and `cd mobile && npm test`.

CI: `.github/workflows/ci.yml` runs on push and pull_request to `main`: a backend job (.NET from `global.json`, `dotnet test backend/`, Testcontainers on the runner's Docker) and a mobile job (Node 22, `npm ci`, `tsc --noEmit`, `eslint .`, `npm test`). The runner's clock has 100 ns ticks and PostgreSQL stores microseconds, so tests that compare a fake-clock time with a stored one must start the clock on a whole microsecond.

## Phases

Stop after each one (see top of file).

0. **Scaffold.** Repo layout, solution, API with `/api/health`, test project, simulator project, `docker-compose.yml` with postgres (healthcheck) + mosquitto + api, `.env.example`, README skeleton. Acceptance: `docker compose up` → `/api/health` returns 200.
1. **Persistence and auth.** Entities, first migration, seed, Identity + JWT login/refresh/logout/me, rate limiting, auth tests.
2. **Access and REST.** Access module, vehicles/fleets/track/events/admin endpoints with role-shaped DTOs, access tests.
3. **Ingest and simulator.** MQTTnet subscriber, ingest rules above, simulator, compose service for it, ingest tests. Acceptance: with compose up, `vehicle_states` changes every second.
4. **Realtime.** SignalR hub, groups, broadcaster, offline monitor, Last Will handling, realtime and offline tests.
5. **Mobile.** Login, map, list, detail, live updates, reconnect and resync, banner, Jest tests, APK build.
6. **Finish.** Complete README (prerequisites: Docker, .NET 10 SDK, Node LTS, JDK 17, Android SDK; how to find the laptop's LAN IP; seed users; how to run tests; how to build/install the APK; troubleshooting), verify from a clean clone, list screenshots/video to record.
