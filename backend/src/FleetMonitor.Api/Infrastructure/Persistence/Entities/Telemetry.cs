using System.Text.Json;

namespace FleetMonitor.Api.Infrastructure.Persistence.Entities;

// History of every accepted telemetry message. (VehicleId, Seq) is unique so QoS 1 duplicates are ignored.
public class Telemetry
{
    public long Id { get; set; }
    public Guid VehicleId { get; set; }
    public long Seq { get; set; }

    // Vehicle time (`ts` in the payload).
    public DateTime RecordedAt { get; set; }

    // Server receive time.
    public DateTime ReceivedAt { get; set; }

    public double Lat { get; set; }
    public double Lon { get; set; }
    public double? AltitudeM { get; set; }
    public double BatteryPct { get; set; }
    public double? SpeedMps { get; set; }
    public double? HeadingDeg { get; set; }
    public VehicleStatus Status { get; set; }
    public JsonDocument? Extra { get; set; }
}
