namespace FleetMonitor.Api.Infrastructure.Persistence.Entities;

// Connectivity and status transitions, newest first in the API.
public class VehicleEvent
{
    public long Id { get; set; }
    public Guid VehicleId { get; set; }
    public VehicleEventType Type { get; set; }
    public string? FromValue { get; set; }
    public string? ToValue { get; set; }
    public DateTime OccurredAt { get; set; }
}
