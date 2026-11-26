using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Realtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FleetMonitor.Api.Modules.Ingest;

public enum IngestOutcome
{
    Stored,          // new telemetry, latest state updated
    StoredLate,      // new telemetry but older than the latest state: history only
    Duplicate,       // same (vehicle, seq) already stored: nothing changed
    WentOffline,     // connection topic "offline" (Last Will) applied
    Ignored,         // nothing to do (e.g. "online" message, already offline)
    UnknownVehicle,
    Rejected,        // invalid topic or payload
}

public sealed record IngestResult(IngestOutcome Outcome, string? Reason = null);

// Applies one MQTT message to the database (CLAUDE.md "Ingest rules"). Called by MqttIngestService
// for every message, one at a time and in order, and directly by the tests.
// Returns only after the transaction has committed and the change has been handed to the publisher;
// the caller acknowledges the MQTT message after that.
public sealed class IngestHandler(
    AppDbContext db,
    IVehicleChangePublisher publisher,
    IOptions<MqttOptions> options,
    ILogger<IngestHandler> logger)
{
    // vehicles/{code}/... -> code (or null). Only used for the log scope; HandleAsync validates the topic.
    public static string? VehicleCodeOf(string topic) =>
        topic.Split('/') is ["vehicles", { Length: > 0 } code, ..] ? code : null;

    public async Task<IngestResult> HandleAsync(string topic, ReadOnlyMemory<byte> payload, DateTime receivedAt, CancellationToken ct)
    {
        // vehicles/{code}/telemetry | vehicles/{code}/connection
        var parts = topic.Split('/');
        if (parts is not ["vehicles", { Length: > 0 } code, "telemetry" or "connection"])
            return Reject(topic, "unexpected topic");
        var kind = parts[2];

        if (payload.Length > options.Value.MaxPayloadBytes)
            return Reject(topic, $"payload larger than {options.Value.MaxPayloadBytes} bytes");

        var vehicle = await db.Vehicles.AsNoTracking()
            .Where(v => v.Code == code)
            .Select(v => new { v.Id, v.FleetId })
            .SingleOrDefaultAsync(ct);
        if (vehicle is null)
        {
            logger.LogWarning("Ignoring message on {Topic}: unknown vehicle code", topic);
            return new IngestResult(IngestOutcome.UnknownVehicle);
        }

        return kind == "telemetry"
            ? await HandleTelemetryAsync(topic, vehicle.Id, vehicle.FleetId, payload, receivedAt, ct)
            : await HandleConnectionAsync(topic, vehicle.Id, vehicle.FleetId, payload, receivedAt, ct);
    }

    private async Task<IngestResult> HandleTelemetryAsync(
        string topic, Guid vehicleId, Guid fleetId, ReadOnlyMemory<byte> payload, DateTime receivedAt, CancellationToken ct)
    {
        var t = TelemetryValidator.Parse(payload.Span, receivedAt, out var error);
        if (t is null)
            return Reject(topic, error!);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // 1. History, idempotent: a QoS 1 redelivery inserts nothing.
        var inserted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO telemetry (vehicle_id, seq, recorded_at, received_at, lat, lon, altitude_m, battery_pct, speed_mps, heading_deg, status, extra)
            VALUES ({vehicleId}, {t.Seq}, {t.Ts}, {receivedAt}, {t.Lat}, {t.Lon}, {t.AltitudeM}, {t.BatteryPct}, {t.SpeedMps}, {t.HeadingDeg}, {t.Status.ToString()}, {t.ExtraJson}::jsonb)
            ON CONFLICT (vehicle_id, seq) DO NOTHING
            """, ct);
        if (inserted == 0)
        {
            // Already processed (we crashed or reconnected before the PUBACK went out). Nothing new to apply.
            await transaction.RollbackAsync(ct);
            return new IngestResult(IngestOutcome.Duplicate);
        }

        // 2. Lock the state row so the decision below cannot race with the offline monitor or
        //    the Last Will handler. The old values decide which events to write.
        var before = (await db.VehicleStates
            .FromSql($"SELECT * FROM vehicle_states WHERE vehicle_id = {vehicleId} FOR UPDATE")
            .AsNoTracking()
            .ToListAsync(ct)).Single();

        var isNewer = before.LastTelemetryAt is null || t.Ts > before.LastTelemetryAt;
        var cameOnline = before.Connectivity == Connectivity.Offline;

        if (isNewer)
        {
            // 3a. Newer than the latest state: overwrite it. The WHERE repeats the ordering rule, so the
            //     update is correct even without the lock.
            using var extra = t.ExtraJson is null ? null : System.Text.Json.JsonDocument.Parse(t.ExtraJson);
            await db.VehicleStates
                .Where(s => s.VehicleId == vehicleId && (s.LastTelemetryAt == null || s.LastTelemetryAt < t.Ts))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, t.Status)
                    .SetProperty(x => x.Connectivity, Connectivity.Online)
                    .SetProperty(x => x.LastSeenAt, receivedAt)
                    .SetProperty(x => x.LastTelemetryAt, t.Ts)
                    .SetProperty(x => x.Lat, t.Lat)
                    .SetProperty(x => x.Lon, t.Lon)
                    .SetProperty(x => x.AltitudeM, t.AltitudeM)
                    .SetProperty(x => x.BatteryPct, t.BatteryPct)
                    .SetProperty(x => x.SpeedMps, t.SpeedMps)
                    .SetProperty(x => x.HeadingDeg, t.HeadingDeg)
                    .SetProperty(x => x.Extra, extra)
                    .SetProperty(x => x.UpdatedAt, receivedAt)
                    .SetProperty(x => x.Version, x => x.Version + 1), ct);
        }
        else
        {
            // 3b. Late message: history only. It still proves the vehicle is alive.
            await db.VehicleStates
                .Where(s => s.VehicleId == vehicleId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Connectivity, Connectivity.Online)
                    .SetProperty(x => x.LastSeenAt, receivedAt)
                    .SetProperty(x => x.UpdatedAt, receivedAt)
                    .SetProperty(x => x.Version, x => x.Version + 1), ct);
        }

        // 4. Events. Connectivity is a server fact (server time); a status change is a vehicle fact
        //    (vehicle time), so status changes replayed after a backend outage keep their real times.
        if (cameOnline)
            db.VehicleEvents.Add(VehicleEvent.CameOnline(vehicleId, receivedAt));
        if (isNewer && before.Status != t.Status)
            db.VehicleEvents.Add(VehicleEvent.Create(vehicleId, VehicleEventType.StatusChanged, before.Status?.ToString(), t.Status.ToString(), occurredAt: t.Ts, receivedAt));
        await db.SaveChangesAsync(ct);

        var version = await db.VehicleStates.Where(s => s.VehicleId == vehicleId).Select(s => s.Version).SingleAsync(ct);
        await transaction.CommitAsync(ct);

        // 5. After commit: hand over for broadcast.
        if (isNewer)
            await PublishSafelyAsync(() => publisher.PublishStateChangedAsync(new VehicleStateChanged(vehicleId, fleetId), ct));
        else if (cameOnline)
            await PublishSafelyAsync(() => publisher.PublishConnectivityChangedAsync(
                new VehicleConnectivityChanged(vehicleId, fleetId, Connectivity.Online, receivedAt, version), ct));

        return new IngestResult(isNewer ? IngestOutcome.Stored : IngestOutcome.StoredLate);
    }

    private async Task<IngestResult> HandleConnectionAsync(
        string topic, Guid vehicleId, Guid fleetId, ReadOnlyMemory<byte> payload, DateTime receivedAt, CancellationToken ct)
    {
        switch (TelemetryValidator.ParseConnectionState(payload.Span))
        {
            case "online":
                // Online is derived from telemetry, not from this announcement: a connected but silent
                // drone must not look alive.
                return new IngestResult(IngestOutcome.Ignored, "online announcement");
            case "offline":
                break;
            default:
                return Reject(topic, "connection payload must be {\"state\":\"online\"|\"offline\"}");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Conditional update: only an Online vehicle goes Offline, so a repeated Will writes no second event.
        var changed = await db.VehicleStates
            .Where(s => s.VehicleId == vehicleId && s.Connectivity == Connectivity.Online)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Connectivity, Connectivity.Offline)
                .SetProperty(x => x.UpdatedAt, receivedAt)
                .SetProperty(x => x.Version, x => x.Version + 1), ct);
        if (changed == 0)
        {
            await transaction.RollbackAsync(ct);
            return new IngestResult(IngestOutcome.Ignored, "already offline");
        }

        db.VehicleEvents.Add(VehicleEvent.WentOffline(vehicleId, receivedAt));
        await db.SaveChangesAsync(ct);
        var after = await db.VehicleStates.Where(s => s.VehicleId == vehicleId).Select(s => new { s.LastSeenAt, s.Version }).SingleAsync(ct);
        await transaction.CommitAsync(ct);

        await PublishSafelyAsync(() => publisher.PublishConnectivityChangedAsync(
            new VehicleConnectivityChanged(vehicleId, fleetId, Connectivity.Offline, after.LastSeenAt, after.Version), ct));
        return new IngestResult(IngestOutcome.WentOffline);
    }

    // The data is committed at this point; a broadcast failure must not cause a redelivery.
    private async Task PublishSafelyAsync(Func<Task> publish)
    {
        try
        {
            await publish();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Publishing a vehicle change failed; clients resync on their next reconnect");
        }
    }

    private IngestResult Reject(string topic, string reason)
    {
        logger.LogWarning("Rejected message on {Topic}: {Reason}", topic, reason);
        return new IngestResult(IngestOutcome.Rejected, reason);
    }
}
