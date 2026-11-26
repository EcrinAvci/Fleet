using System.Text.Json;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;

namespace FleetMonitor.Api.Modules.Vehicles;

// The two shapes of a vehicle, used by REST and (Phase 4) by SignalR broadcasts.
// They are deliberately separate types, not one type with nullable fields: a Viewer's JSON must not
// contain the full-telemetry keys at all. Fields are null until the vehicle's first telemetry.

// Viewer, Operator, Admin.
public sealed record VehicleSummaryDto(
    Guid Id,
    string Code,
    string Name,
    VehicleType Type,
    Guid FleetId,
    string FleetName,
    VehicleStatus? Status,
    Connectivity Connectivity,
    double? Lat,
    double? Lon,
    double? BatteryPct,
    DateTime? LastSeenAt,
    DateTime? LastTelemetryAt,
    long Version); // clients apply a snapshot or push only if its version is higher than the one they have

// Operator, Admin: summary fields + altitude, speed, heading, extra.
public sealed record VehicleFullDto(
    Guid Id,
    string Code,
    string Name,
    VehicleType Type,
    Guid FleetId,
    string FleetName,
    VehicleStatus? Status,
    Connectivity Connectivity,
    double? Lat,
    double? Lon,
    double? BatteryPct,
    DateTime? LastSeenAt,
    DateTime? LastTelemetryAt,
    long Version,
    double? AltitudeM,
    double? SpeedMps,
    double? HeadingDeg,
    JsonElement? Extra);

// One row of the vehicle query (vehicle + state + fleet name), mapped to either DTO.
public sealed record VehicleRow(
    Guid Id,
    string Code,
    string Name,
    VehicleType Type,
    Guid FleetId,
    string FleetName,
    VehicleStatus? Status,
    Connectivity Connectivity,
    double? Lat,
    double? Lon,
    double? AltitudeM,
    double? BatteryPct,
    double? SpeedMps,
    double? HeadingDeg,
    JsonDocument? Extra,
    DateTime? LastSeenAt,
    DateTime? LastTelemetryAt,
    long Version)
{
    public VehicleSummaryDto ToSummary() =>
        new(Id, Code, Name, Type, FleetId, FleetName, Status, Connectivity, Lat, Lon, BatteryPct, LastSeenAt, LastTelemetryAt, Version);

    public VehicleFullDto ToFull() =>
        new(Id, Code, Name, Type, FleetId, FleetName, Status, Connectivity, Lat, Lon, BatteryPct, LastSeenAt, LastTelemetryAt, Version,
            AltitudeM, SpeedMps, HeadingDeg, Extra?.RootElement);
}

public static class VehicleQueries
{
    // One SQL query: vehicles JOIN vehicle_states JOIN fleets. Apply filters before calling this.
    public static IQueryable<VehicleRow> SelectRows(this IQueryable<Vehicle> vehicles) =>
        vehicles.Select(v => new VehicleRow(
            v.Id, v.Code, v.Name, v.Type, v.FleetId, v.Fleet!.Name,
            v.State!.Status, v.State.Connectivity,
            v.State.Lat, v.State.Lon, v.State.AltitudeM, v.State.BatteryPct, v.State.SpeedMps, v.State.HeadingDeg,
            v.State.Extra, v.State.LastSeenAt, v.State.LastTelemetryAt, v.State.Version));
}

public sealed record TrackPointDto(
    DateTime RecordedAt,
    double Lat,
    double Lon,
    double? AltitudeM,
    double? SpeedMps,
    double? HeadingDeg,
    double BatteryPct,
    VehicleStatus Status);

// truncated: more points than the limit; the newest ones are returned (still in ascending order).
public sealed record TrackDto(Guid VehicleId, DateTime From, DateTime To, bool Truncated, IReadOnlyList<TrackPointDto> Points);

// occurredAt: vehicle time for StatusChanged, server time for CameOnline/WentOffline. receivedAt: always server time.
public sealed record VehicleEventDto(long Id, VehicleEventType Type, string? FromValue, string? ToValue, DateTime OccurredAt, DateTime ReceivedAt);
