namespace FleetMonitor.Api.Infrastructure.Persistence.Entities;

// Connectivity and status transitions, newest first in the API.
public class VehicleEvent
{
    public long Id { get; set; }
    public Guid VehicleId { get; set; }
    public VehicleEventType Type { get; set; }
    public string? FromValue { get; set; }
    public string? ToValue { get; set; }

    // When it happened, on the clock of whoever knows the fact:
    //   StatusChanged  -> vehicle time (`ts` of the telemetry that reported the new status)
    //   CameOnline / WentOffline -> server time (connectivity is derived by the backend)
    // After a backend outage, status changes from the gap therefore keep their real times.
    public DateTime OccurredAt { get; set; }

    // Server time at which the backend processed it (always server clock).
    public DateTime ReceivedAt { get; set; }

    public static VehicleEvent Create(Guid vehicleId, VehicleEventType type, string? from, string? to, DateTime occurredAt, DateTime receivedAt) =>
        new() { VehicleId = vehicleId, Type = type, FromValue = from, ToValue = to, OccurredAt = occurredAt, ReceivedAt = receivedAt };

    public static VehicleEvent WentOffline(Guid vehicleId, DateTime now) =>
        Create(vehicleId, VehicleEventType.WentOffline, nameof(Connectivity.Online), nameof(Connectivity.Offline), now, now);

    public static VehicleEvent CameOnline(Guid vehicleId, DateTime now) =>
        Create(vehicleId, VehicleEventType.CameOnline, nameof(Connectivity.Offline), nameof(Connectivity.Online), now, now);
}
