using System.Text.Json;

namespace FleetMonitor.Api.Infrastructure.Persistence.Entities;

public class Vehicle
{
    public Guid Id { get; set; }

    // Unique, used in MQTT topics: vehicles/{code}/telemetry.
    public required string Code { get; set; }
    public required string Name { get; set; }
    public VehicleType Type { get; set; }
    public Guid FleetId { get; set; }
    public DateTime CreatedAt { get; set; }

    public Fleet? Fleet { get; set; }
    public VehicleState? State { get; set; }
}

// Latest known state, one row per vehicle. Created together with the vehicle
// (Offline, no telemetry yet) so ingest only ever updates it.
public class VehicleState
{
    public Guid VehicleId { get; set; }

    // Null until the first telemetry message arrives.
    public VehicleStatus? Status { get; set; }
    public Connectivity Connectivity { get; set; }

    // Server receive time of the last message (drives offline detection).
    public DateTime? LastSeenAt { get; set; }

    // Vehicle timestamp (`ts`) of the telemetry the state was taken from (drives ordering).
    public DateTime? LastTelemetryAt { get; set; }

    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public double? AltitudeM { get; set; }
    public double? BatteryPct { get; set; }
    public double? SpeedMps { get; set; }
    public double? HeadingDeg { get; set; }
    public JsonDocument? Extra { get; set; }
    public DateTime UpdatedAt { get; set; }

    // Incremented by every write to this row (ingest, Last Will, offline monitor), always inside the
    // same statement / row lock. Clients keep the highest version they have seen and ignore anything
    // older, for REST snapshots and pushes alike. lastTelemetryAt cannot do this: it does not change
    // when only the connectivity changes.
    public long Version { get; set; }

    public Vehicle? Vehicle { get; set; }
}
