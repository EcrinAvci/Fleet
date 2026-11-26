using System.ComponentModel.DataAnnotations;

namespace FleetMonitor.Api.Modules.Realtime;

// Configuration section "Realtime".
public sealed class RealtimeOptions
{
    public const string Section = "Realtime";

    // Off only in tests that do not exercise it (it would flip their test vehicles to Offline).
    public bool OfflineMonitorEnabled { get; set; } = true;

    [Range(1, 3600)] public int OfflineCheckIntervalSeconds { get; set; } = 10;

    // A vehicle that has sent nothing for this long is marked Offline (catches "connected but silent").
    [Range(1, 86_400)] public int OfflineAfterSeconds { get; set; } = 60;

    // Pending broadcasts. Only fills if SignalR sends stall for a long time; then updates are dropped
    // (clients resync from REST on reconnect) rather than slowing down ingest.
    [Range(1, 1_000_000)] public int BroadcastQueueCapacity { get; set; } = 10_000;

    // Upper bound for one group send. A client whose connection has stopped reading would otherwise make
    // the send wait, and with it every broadcast queued behind it.
    [Range(100, 60_000)] public int BroadcastSendTimeoutMs { get; set; } = 2_000;
}
