# Demo script

What to record for the submission: a set of screenshots (saved in [`screenshots/`](screenshots/)) and one 2–3 minute
video. Everything below runs against the local stack from the [README](../README.md#quick-start).

## Preparation (5 minutes, before recording)

1. **Stack running** with the demo seed: `docker compose up -d`, then `curl http://localhost:8080/api/health` → `Healthy`.
2. **Shorter outages for the video.** By default a drone drops its connection every 3 minutes. For the recording,
   restart the simulator so that the first drop comes about 45 s after it starts and lasts 25 s:

   ```sh
   SIM_DROP_EVERY_SECONDS=45 SIM_OUTAGE_SECONDS=25 SIM_SILENCE_EVERY_SECONDS=0 docker compose up -d simulator
   ```

   (Values set in the shell override `.env`. Run plain `docker compose up -d simulator` afterwards to go back.)
3. **Two devices side by side**, both with the APK installed (README → [Mobile app](../README.md#mobile-app)):
   - **Left: `operator.all@demo.local`** (Operator, both fleets): sees all six drones and full telemetry.
   - **Right: `viewer.ank@demo.local`** (Viewer, Ankara only): sees three drones, summary fields only.

   A phone plus an emulator works, or two phones. To record both screens in one video, mirror the phone to the laptop
   (for example with `scrcpy`) and place the emulator window next to it; record the laptop screen.
4. **A terminal** visible or ready in a second window, in the repository folder, with these commands at hand:

   ```sh
   docker compose logs -f simulator | grep --line-buffered -E "drops|connected"   # shows which drone drops
   docker compose restart api
   ```

5. Sign in on both devices and open the **Map** tab on both. The banner should say **Live**.

## Screenshots

Save as PNG in `docs/screenshots/` with these names (the README can then link them).

| File | Device / user | What it shows |
| --- | --- | --- |
| `01-login.png` | any | Login screen with the server field (`<LAN-IP>:8080`) |
| `02-map-operator.png` | Operator (both fleets) | Map with markers coloured by status, legend, OSM attribution, banner `Live` |
| `03-map-viewer.png` | Ankara Viewer | Map with only the three Ankara drones |
| `04-list-filter.png` | Operator | Vehicles list with a status filter selected (e.g. `Charging` or `Fault`) |
| `05-detail-operator.png` | Operator | Vehicle detail: summary, telemetry (altitude, speed, heading, `extra`), track with current position |
| `06-detail-events.png` | Operator | Same screen scrolled down: event list (status changes, went offline / came online) |
| `07-detail-viewer.png` | Ankara Viewer | Vehicle detail with the summary only: no telemetry, track or events |
| `08-offline-drone.png` | either | A grey (offline) marker or list row during a drone's outage |
| `09-banner-reconnecting.png` | either | Banner `Reconnecting…` (taken right after `docker compose restart api`) |
| `10-banner-offline.png` | either | Banner `Offline – data from … ago` (phone in airplane mode for more than 30 s) |
| `11-profile.png` | Ankara Viewer | Profile tab: role `Viewer`, fleet `Ankara` |
| `12-api-logs.png` | terminal | `docker compose logs api`: one JSON log line with `TraceId` or `VehicleCode` in its scopes |

## Video (about 2:40)

Each step lists what to do and one sentence to say. Times are approximate.

| Time | Do | Say |
| --- | --- | --- |
| 0:00 | Show both devices on the **Map** tab, banner `Live`. | "Two users on the same backend: on the left an operator with both fleets, on the right a viewer who may only see the Ankara fleet." |
| 0:15 | Left: zoom out so both cities are visible. Right: show the three Ankara markers. | "The server decides what each user receives. The viewer's phone never gets Istanbul data, not even over the live connection." |
| 0:30 | Both: let the markers move for a few seconds. | "The drones send telemetry every second over MQTT; the API pushes every change over SignalR. Colours are the operational status." |
| 0:45 | Left: tap an Ankara drone → detail. Scroll through telemetry, track and events. | "An operator sees full telemetry, the last hour's track, which keeps growing while I watch, and the status events." |
| 1:05 | Right: tap the same drone → detail. | "The viewer gets the summary only. This is enforced by the backend: the viewer's payload does not contain these fields, and track or events would return 403." |
| 1:20 | Both back to the map/list. Wait for the simulator's drop (terminal shows `… drops its connection`). | "Now a drone loses its connection without saying goodbye." |
| 1:25 | Point at the marker turning grey / the row showing `Offline`. | "The broker publishes the drone's Last Will, and the backend marks it offline immediately and writes an event." |
| 1:45 | After about 25 s the drone comes back: marker coloured again, `Online`. | "When it reconnects, its next message brings it back online." |
| 1:55 | Terminal: `docker compose restart api`. Both banners show `Reconnecting…`, then `Live` again. | "Now I restart the API. The apps show Reconnecting and resync on their own." |
| 2:15 | Left: open a drone's detail and show the track across the restart; optionally run the query below. | "Nothing was lost: while the API was down the broker kept the telemetry in the API's persistent session and delivered it after the restart." |
| 2:30 | Right: switch the phone to airplane mode for about 40 s (the banner turns to `Offline – data from … ago` after 30 s), then back. | "Without a network the banner says how old the data is, and on return it reconnects and reloads." |
| 2:45 | End on both devices `Live`. | "That's FleetMonitor." |

Proof of no data loss across the restart (run about 30 s after it): for every drone the number of rows equals the
range of `seq`, so no message is missing, and `max_delay` shows the messages that waited in the broker.

```sh
docker compose exec postgres psql -U fleetmonitor -d fleetmonitor -c "
SELECT v.code, count(*) AS received, max(t.seq) - min(t.seq) + 1 AS expected,
       max(t.received_at - t.recorded_at) AS max_delay
FROM telemetry t JOIN vehicles v ON v.id = t.vehicle_id
WHERE t.recorded_at > now() - interval '2 minutes'
GROUP BY v.code ORDER BY v.code;"
```

(Use a window that does not include a simulator restart: a restarted simulator starts `seq` at a new, higher value.)

### Tips

- If the drop picks an Istanbul drone, only the left device shows it; that is the access rule working. Restart the
  simulator (step 2 of the preparation) to get another drop 45 s later.
- Airplane mode on an emulator: `adb shell cmd connectivity airplane-mode enable` (and `disable`). The app is live
  again within about 10 s after the network returns.
- When finished: `docker compose up -d simulator` restores the normal outage timing from `.env`.
