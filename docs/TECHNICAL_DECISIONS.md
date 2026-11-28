# Technical Decisions

Türkçe: [TECHNICAL_DECISIONS.tr.md](TECHNICAL_DECISIONS.tr.md)

## 1. What I would clarify before implementation

These questions would change the design the most. I had no answers to them, so section 2 lists the assumption I took for each, preferring the option that is cheaper to change later.

1. **Access model.** Is access limited only by role, or also by fleet, region or customer? This decides whether every query and every live update must be filtered by data, not just by endpoint.
2. **Vehicle integration.** How do vehicles send data (protocol, authentication, message format), and which telemetry fields exist?
3. **Scale.** How many vehicles are there, and how often does each report? This decides whether one instance and PostgreSQL are enough.
4. **Statuses and "offline".** Which operational statuses exist, and after how much silence is a vehicle considered offline?
5. **Scope.** Is the app for monitoring only, or must it also send commands to vehicles?
6. **History.** What counts as "previous activity", and how long must it be kept?
7. **Administration.** Who creates users and vehicles and assigns them to fleets, and does the app need screens for that?

## 2. Assumptions and why

| Assumption | Why |
| --- | --- |
| Access is role plus fleet. A Viewer sees status, position and battery; an Operator also sees full telemetry, track and events; an Admin sees everything in every fleet. | The stricter model. Dropping fleet scoping later is easy; adding it to a role-only design would touch every query. |
| The vehicles are drones that publish JSON over MQTT (QoS 1) with a per-vehicle sequence number, and use a Last Will to signal a lost connection. A simulator plays them. | MQTT is the usual protocol for vehicles on unreliable networks. Only the ingest module would change for another protocol. |
| Telemetry fields are only partly known. Known fields are columns; anything else goes into a `JSONB` column. | New fields arrive without a migration. |
| Up to about 100 vehicles, each reporting every 1–5 s. One backend instance. | Fits one ASP.NET Core process and PostgreSQL with no extra infrastructure. |
| Statuses are Active, Idle, Charging, Fault and Maintenance. "Offline" is separate and derived by the backend: a Last Will, or 60 s without a message. | A vehicle that lost its connection cannot report it. |
| Messages can be duplicated, late or out of order. | QoS 1 redelivers, and vehicles replay buffered data after reconnecting. |
| Monitoring only, no commands to vehicles. | The brief only mentions viewing and monitoring. |
| Activity history is the location track plus status and connectivity events, kept for 30 days (the cleanup job is not built yet; see section 4). | Enough to review recent activity without unbounded growth. |
| Users, vehicles and fleet assignments are managed through seed data and admin-only API endpoints, with no admin screens. | The brief is about operations staff watching vehicles. |
| The app runs on Android, on the same network as the backend. The server address is entered on the login screen. | Matches the demo setup; no address is built into the APK. |

## 3. Main components and why

The system is one ASP.NET Core backend on .NET 10, structured as a modular monolith. Vehicles reach it over MQTT, the mobile app over REST and SignalR, and PostgreSQL is the only data store. After running `./setup.sh` once, everything except the app starts with `docker compose up`.

![System architecture](architecture.png)

All backend modules read and write PostgreSQL. REST requests and SignalR pushes both go through the same fleet and role check.

### Key decisions

- **Modular monolith, not microservices.** The domain boundaries are not known yet, the scale is small and the team is one person, so splitting early risks splitting in the wrong place. Modules (Auth, Access, Vehicles, Admin, Ingest, Realtime) talk through interfaces in one process and can be extracted later.
- **One protocol per leg.** MQTT for vehicles; REST plus SignalR for the app. The app loads a REST snapshot, then applies SignalR pushes.
- **Authorization in one place.** The Access module reads role and fleets from the database on every request, so a change applies immediately; the role in the JWT is informational only. REST and the SignalR hub both use it. A vehicle the user cannot see returns 404, indistinguishable from one that does not exist; a visible vehicle with an insufficient role returns 403. Viewer and full responses are separate types, so a Viewer's JSON does not contain the restricted fields at all, live updates included. When an admin changes a user's fleets, the server closes that user's open connections.
- **Own login instead of Keycloak.** ASP.NET Core Identity with 15-minute access tokens and refresh tokens that are stored hashed and rotated on every use; reusing an old refresh token revokes all of the user's sessions. Keycloak would only cover login and roles, at the cost of a mobile OIDC flow, another container and harder tests. Tokens are validated with standard JWT Bearer middleware, so an external provider is a configuration change.
- **PostgreSQL only.** Relational tables plus `JSONB` cover both known and unknown telemetry. No time-series database is needed at this scale.
- **.NET 10.** The current LTS release; .NET 11 is a short-term release.

### Data consistency

- **Duplicates:** a unique index on vehicle and sequence number. The simulator starts its sequence from the current time, so a restart never reuses numbers.
- **Order:** the current state only moves forward in vehicle time; late messages go into history only.
- **No loss when the backend is down:** the backend's MQTT session is persistent and each message is acknowledged only after it is committed, so the broker keeps and redelivers the backlog. Verified by stopping the API for 30 s: every missed message was stored and no state went backwards.
- **Snapshot vs push:** each vehicle state carries a version number that increases on every change. The app applies a snapshot or a push only if its version is newer, so an old snapshot cannot undo a newer push.
- **Event times:** status changes use the vehicle's time, connectivity changes the server's time, and every event also records when the server received it.

### Connection failures

- **Vehicle drops:** a Last Will marks it offline immediately; a background job catches vehicles that stay connected but go silent for 60 s.
- **Broker down:** the backend reconnects with backoff and resubscribes; health reports Degraded meanwhile.
- **Database down at startup:** the backend retries for up to 60 s, then exits so Docker restarts it. A real failure found this: running as PID 1 in the container, the crashed process spun at 100 % CPU instead of exiting, so it was never restarted. Fixed with an init process for the .NET services and a restart policy on every service.
- **App:** reconnects automatically (at most 10 s apart), resyncs after every reconnect and when it returns from the background, and shows a banner with the age of its data. If reconnecting keeps failing, it checks the session and signs out when it is no longer valid.
- **Slow clients:** each live update has a 2 s send timeout, so one bad connection cannot delay everyone else.

### Security

- No shared secrets: for a new installation, `setup.sh` generates a random signing key and random database and broker passwords, and the API refuses to start with the placeholder key.
- Login is rate limited per IP and locks an account after 5 failures. Every failed login takes the same time, so response times do not reveal which emails exist.
- The broker refuses anonymous clients; the database and broker are reachable only from the host.
- Logs are structured JSON with a trace id that is also returned to the client. A test checks that no password, token or token hash ever appears in them.

### How it was verified

- 157 backend tests against real PostgreSQL and Mosquitto in Testcontainers, and 76 mobile unit tests. Key tests were checked by breaking the code on purpose and confirming they fail.
- Manual checks: API and broker outages, a full Docker restart, a clean clone following the README, and the app on a physical Android phone with two users side by side.

## 4. What I left out or simplified

I kept the scope to monitoring and made that part reliable rather than adding half-finished features.

| Left out or simplified | Why | With more time |
| --- | --- | --- |
| Commands to vehicles | The brief asks for monitoring only. | A separate command flow with confirmations, vehicle acknowledgements, an audit log and its own permission. |
| Admin screens, creating users, editing or deleting vehicles | Not needed to monitor vehicles. Admins can list users, change fleet assignments and register vehicles through the API. | Endpoints for the rest, plus a "vehicle removed" push so open apps update. |
| Data retention | Telemetry and expired refresh tokens are never deleted. | A daily background job with the 30-day limit and downsampling of old tracks. |
| Per-vehicle MQTT accounts and TLS | The broker already limits the backend to reading and the simulator to writing vehicle topics, but all vehicles share one account. | One account per vehicle, allowed to publish only to its own topic, over TLS. |
| HTTPS | The demo runs on a local network; the Android app allows plain HTTP for it. | TLS through a reverse proxy, plain HTTP disabled in the app. |
| More than one backend instance | One instance fits the assumed load; the MQTT client id and the open-connection registry are per instance. | MQTT shared subscriptions and a Redis backplane for SignalR. |
| Alerts, offline data on the phone, iOS | Not in the brief; only Android was built and tested. | Rules such as low battery or fault with push notifications; a local cache; an iOS build of the same code. |

### Known limitations

- **Strict refresh-token reuse detection.** If a refresh response is lost, or the app is killed between the server rotating the token and the phone saving it, the next refresh looks like reuse and every session of that user ends. I chose security over convenience; the app shares one refresh between all callers so normal use never triggers it.
- **Broker crash.** Mosquitto saves its queue to disk every 60 s, so a crash can lose up to about a minute of queued messages.
- **First install.** Telemetry sent before the backend has ever connected to the broker is lost, because its session does not exist yet.
- **Role changes.** There are no endpoints to change roles or delete users. If done in the database, REST applies them on the next request; an open live connection keeps its old groups until it reconnects or its access token expires (15 min).
- **Login rate limit per IP.** Behind Docker's network translation, all clients may appear to come from one address and share the limit.
