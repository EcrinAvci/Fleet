using System.Text.Json;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;

namespace FleetMonitor.Api.Modules.Ingest;

// Wire format of vehicles/{code}/telemetry (see CLAUDE.md "MQTT contract"). Everything is nullable
// so a missing field is reported as a validation error rather than silently defaulting to 0.
public sealed record TelemetryPayload(
    long? Seq,
    DateTimeOffset? Ts,
    string? Status,
    double? Lat,
    double? Lon,
    double? AltitudeM,
    double? BatteryPct,
    double? SpeedMps,
    double? HeadingDeg,
    JsonElement? Extra);

// Wire format of vehicles/{code}/connection: {"state":"online"} or {"state":"offline"} (Last Will).
public sealed record ConnectionPayload(string? State);

// A telemetry message that passed validation.
public sealed record ValidTelemetry(
    long Seq,
    DateTime Ts,
    VehicleStatus Status,
    double Lat,
    double Lon,
    double? AltitudeM,
    double BatteryPct,
    double? SpeedMps,
    double? HeadingDeg,
    string? ExtraJson);

public static class TelemetryValidator
{
    public static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Returns the parsed message, or null with the reason it was rejected.
    public static ValidTelemetry? Parse(ReadOnlySpan<byte> payload, DateTime receivedAt, out string? error)
    {
        TelemetryPayload? p;
        try
        {
            p = JsonSerializer.Deserialize<TelemetryPayload>(payload, Json);
        }
        catch (JsonException ex)
        {
            error = $"malformed JSON: {ex.Message}";
            return null;
        }

        error = p switch
        {
            null => "empty payload",
            { Seq: null or < 0 } => "seq missing or negative",
            { Ts: null } => "ts missing",
            { Status: null } => "status missing",
            { Lat: null or < -90 or > 90 } => "lat missing or outside [-90, 90]",
            { Lon: null or < -180 or > 180 } => "lon missing or outside [-180, 180]",
            { BatteryPct: null or < 0 or > 100 } => "batteryPct missing or outside [0, 100]",
            { SpeedMps: < 0 } => "speedMps negative",
            { HeadingDeg: < 0 or >= 360 } => "headingDeg outside [0, 360)",
            { Extra: { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null) } } => "extra must be a JSON object",
            _ when p.Ts!.Value.UtcDateTime > receivedAt + MaxClockAhead => "ts more than 5 minutes in the future",
            _ when !Enum.TryParse<VehicleStatus>(p.Status, ignoreCase: false, out _) || int.TryParse(p.Status, out _) =>
                $"unknown status '{p.Status}'",
            _ => null,
        };
        if (error is not null)
            return null;

        return new ValidTelemetry(
            p!.Seq!.Value,
            p.Ts!.Value.UtcDateTime,
            Enum.Parse<VehicleStatus>(p.Status!),
            p.Lat!.Value,
            p.Lon!.Value,
            p.AltitudeM,
            p.BatteryPct!.Value,
            p.SpeedMps,
            p.HeadingDeg,
            p.Extra is { ValueKind: JsonValueKind.Object } extra ? extra.GetRawText() : null);
    }

    public static string? ParseConnectionState(ReadOnlySpan<byte> payload)
    {
        try
        {
            return JsonSerializer.Deserialize<ConnectionPayload>(payload, Json)?.State;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
