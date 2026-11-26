using System.Threading.Channels;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Modules.Vehicles;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FleetMonitor.Api.Modules.Realtime;

// IVehicleChangePublisher for SignalR.
//
//   ingest consumer / offline monitor ──Publish*: TryWrite, returns at once──► bounded queue ──► this sender
//                                                                                                 ├─ load row (one query)
//                                                                                                 └─ send to fleet groups
//
// The publisher side never waits for the database or for slow clients, so broadcasting cannot slow
// down ingest. Failures are logged and not retried: a client that missed an update resyncs from REST
// on its next (re)connect.
public sealed class VehicleBroadcaster(
    IHubContext<VehicleHub> hub,
    IServiceScopeFactory scopeFactory,
    IOptions<RealtimeOptions> options,
    ILogger<VehicleBroadcaster> logger) : BackgroundService, IVehicleChangePublisher
{
    private readonly TimeSpan _sendTimeout = TimeSpan.FromMilliseconds(options.Value.BroadcastSendTimeoutMs);

    private readonly Channel<object> _queue = Channel.CreateBounded<object>(
        new BoundedChannelOptions(options.Value.BroadcastQueueCapacity) { SingleReader = true });

    public Task PublishStateChangedAsync(VehicleStateChanged change, CancellationToken ct) => Enqueue(change);

    public Task PublishConnectivityChangedAsync(VehicleConnectivityChanged change, CancellationToken ct) => Enqueue(change);

    private Task Enqueue(object change)
    {
        if (!_queue.Writer.TryWrite(change))
            logger.LogWarning("Broadcast queue full; dropping {Change}", change);
        return Task.CompletedTask;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var change in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await SendAsync(change, stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Broadcasting {Change} failed (not retried)", change);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task SendAsync(object change, CancellationToken ct)
    {
        switch (change)
        {
            case VehicleStateChanged state:
            {
                // Loaded at send time, so clients get the latest committed state (same query and DTOs as REST).
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var row = await db.Vehicles.AsNoTracking().Where(v => v.Id == state.VehicleId).SelectRows().SingleOrDefaultAsync(ct);
                if (row is null)
                    return; // deleted in the meantime

                await SendWithTimeoutAsync(hub.Clients.Group(VehicleGroups.Summary(row.FleetId)), HubMessages.VehicleUpdated, row.ToSummary(), ct);
                await SendWithTimeoutAsync(hub.Clients.Group(VehicleGroups.Full(row.FleetId)), HubMessages.VehicleUpdated, row.ToFull(), ct);
                break;
            }
            case VehicleConnectivityChanged connectivity:
            {
                var dto = new ConnectivityChangedDto(connectivity.VehicleId, connectivity.Connectivity, connectivity.LastSeenAt, connectivity.Version);
                await SendWithTimeoutAsync(
                    hub.Clients.Groups(VehicleGroups.Summary(connectivity.FleetId), VehicleGroups.Full(connectivity.FleetId)),
                    HubMessages.ConnectivityChanged, dto, ct);
                break;
            }
        }
    }

    // Healthy connections receive the message immediately; only a connection that has stopped reading
    // keeps the send waiting. After the timeout we stop waiting for it and move on to the next broadcast.
    // That client has missed an update and resyncs from REST on its next reconnect.
    private async Task SendWithTimeoutAsync(IClientProxy target, string method, object payload, CancellationToken stoppingToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(_sendTimeout);
        try
        {
            await target.SendAsync(method, payload, timeout.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("Sending {Method} took longer than {Timeout} ms (a client is not reading); moving on", method, _sendTimeout.TotalMilliseconds);
        }
    }
}
