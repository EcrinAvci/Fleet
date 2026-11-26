using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FleetMonitor.Api.Modules.Realtime;

// Second line of offline detection, next to the Last Will: catches vehicles that stay connected but
// go silent, and Last Wills the backend missed (e.g. while it was down).
// Runs every OfflineCheckIntervalSeconds on the injected TimeProvider (FakeTimeProvider in tests).
public sealed class OfflineMonitor(
    IServiceScopeFactory scopeFactory,
    IVehicleChangePublisher publisher,
    TimeProvider clock,
    IOptions<RealtimeOptions> options,
    ILogger<OfflineMonitor> logger) : BackgroundService
{
    private readonly RealtimeOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.OfflineMonitorEnabled)
            return;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.OfflineCheckIntervalSeconds), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Offline check failed; trying again in {Interval}s", _options.OfflineCheckIntervalSeconds);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    // Marks every Online vehicle that has been silent for longer than OfflineAfterSeconds as Offline.
    // Returns how many were marked.
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var silentSince = now - TimeSpan.FromSeconds(_options.OfflineAfterSeconds);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // FOR UPDATE: ingest locks the same row. If a message for one of these vehicles is being processed,
        // we wait for it, and PostgreSQL re-checks the WHERE on the updated row, so it is no longer selected.
        var silent = await db.VehicleStates
            .FromSql($"""
                SELECT * FROM vehicle_states
                WHERE connectivity = {nameof(Connectivity.Online)} AND (last_seen_at IS NULL OR last_seen_at < {silentSince})
                FOR UPDATE
                """)
            .AsNoTracking()
            .ToListAsync(ct);
        if (silent.Count == 0)
            return 0;

        var ids = silent.Select(s => s.VehicleId).ToList();
        await db.VehicleStates
            .Where(s => ids.Contains(s.VehicleId))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Connectivity, Connectivity.Offline)
                .SetProperty(x => x.UpdatedAt, now)
                .SetProperty(x => x.Version, x => x.Version + 1), ct);
        db.VehicleEvents.AddRange(ids.Select(id => VehicleEvent.WentOffline(id, now)));
        await db.SaveChangesAsync(ct);

        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, v.Code, v.FleetId, v.State!.Version })
            .ToDictionaryAsync(v => v.Id, ct);

        await transaction.CommitAsync(ct);

        logger.LogInformation("Marked {Count} vehicle(s) offline after {Seconds}s of silence: {Codes}",
            silent.Count, _options.OfflineAfterSeconds, string.Join(", ", vehicles.Values.Select(v => v.Code)));

        foreach (var state in silent)
        {
            await publisher.PublishConnectivityChangedAsync(
                new VehicleConnectivityChanged(
                    state.VehicleId, vehicles[state.VehicleId].FleetId, Connectivity.Offline, state.LastSeenAt, vehicles[state.VehicleId].Version), ct);
        }
        return silent.Count;
    }
}
