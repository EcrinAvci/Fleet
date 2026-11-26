using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace FleetMonitor.Api.Modules.Ingest;

// Shared between MqttIngestService (writes) and the health check (reads).
public sealed class MqttConnectionState
{
    private volatile bool _connected;

    public bool IsConnected => _connected;

    public void Set(bool connected) => _connected = connected;
}

// Degraded (HTTP 200 on /api/health) while the broker is unreachable: the API still serves REST,
// but no new telemetry arrives. The database check decides Unhealthy (503).
public sealed class MqttHealthCheck(MqttConnectionState state, IOptions<MqttOptions> options) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(
            !options.Value.Enabled ? HealthCheckResult.Healthy("MQTT ingest disabled.")
            : state.IsConnected ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded("Not connected to the MQTT broker."));
}
