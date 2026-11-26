using FleetMonitor.Api.Infrastructure.Persistence.Entities;

namespace FleetMonitor.Api.Modules.Realtime;

// The vehicle's latest state changed (newer telemetry was applied). Realtime loads the row and
// broadcasts VehicleSummaryDto / VehicleFullDto to the fleet's groups.
public sealed record VehicleStateChanged(Guid VehicleId, Guid FleetId);

// Only the connectivity changed (Last Will, offline monitor, or a late message that proved the
// vehicle is alive without changing its latest state).
public sealed record VehicleConnectivityChanged(Guid VehicleId, Guid FleetId, Connectivity Connectivity, DateTime? LastSeenAt);

// Called by Ingest (and the offline monitor) AFTER the database transaction has committed,
// so clients are never told about a change that was rolled back.
public interface IVehicleChangePublisher
{
    Task PublishStateChangedAsync(VehicleStateChanged change, CancellationToken ct);
    Task PublishConnectivityChangedAsync(VehicleConnectivityChanged change, CancellationToken ct);
}

// Phase 3 placeholder; Phase 4 replaces it with the SignalR broadcaster.
public sealed class NoOpVehicleChangePublisher : IVehicleChangePublisher
{
    public Task PublishStateChangedAsync(VehicleStateChanged change, CancellationToken ct) => Task.CompletedTask;
    public Task PublishConnectivityChangedAsync(VehicleConnectivityChanged change, CancellationToken ct) => Task.CompletedTask;
}
