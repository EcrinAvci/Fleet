using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Realtime;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace FleetMonitor.Api.Tests.Realtime;

// RunOnceAsync called directly: exact rules. The timer is set to an hour so the background loop never
// runs concurrently with the test.
[Collection("Api")]
public class OfflineMonitorTests(ApiFixture api) : IAsyncLifetime
{
    // Whole microseconds: PostgreSQL stores timestamptz with microsecond precision, while DateTimeOffset.UtcNow
    // on Linux has 100 ns ticks, so an unrounded start time would not compare equal after a round trip.
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UnixEpoch.AddMicroseconds(
        (DateTimeOffset.UtcNow - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond));
    private ApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new ApiFactory(api.ConnectionString,
            new Dictionary<string, string?>
            {
                ["Realtime:OfflineMonitorEnabled"] = "true",
                ["Realtime:OfflineCheckIntervalSeconds"] = "3600",
                ["Realtime:OfflineAfterSeconds"] = "60",
            },
            s => s.AddSingleton<TimeProvider>(_clock));
        _ = _factory.Services;
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _factory.DisposeAsync().AsTask();

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private Task<Guid> OnlineVehicleLastSeenAsync(TimeSpan ago) =>
        api.CreateVehicleAsync("Istanbul", s =>
        {
            s.Connectivity = Connectivity.Online;
            s.Status = VehicleStatus.Active;
            s.LastSeenAt = Now - ago;
            s.LastTelemetryAt = Now - ago;
        });

    private async Task<(Connectivity Connectivity, List<VehicleEvent> Events)> LoadAsync(Guid id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (
            await db.VehicleStates.Where(s => s.VehicleId == id).Select(s => s.Connectivity).SingleAsync(),
            await db.VehicleEvents.AsNoTracking().Where(e => e.VehicleId == id).ToListAsync());
    }

    private Task<int> RunMonitorAsync() => _factory.Services.GetRequiredService<OfflineMonitor>().RunOnceAsync(CancellationToken.None);

    [Fact]
    public async Task Silent_vehicle_becomes_offline_with_an_event_and_a_recent_one_stays_online()
    {
        var silent = await OnlineVehicleLastSeenAsync(TimeSpan.FromSeconds(61));
        var recent = await OnlineVehicleLastSeenAsync(TimeSpan.FromSeconds(59));

        await RunMonitorAsync();

        var (silentConnectivity, silentEvents) = await LoadAsync(silent);
        Assert.Equal(Connectivity.Offline, silentConnectivity);
        var wentOffline = Assert.Single(silentEvents, e => e.Type == VehicleEventType.WentOffline);
        Assert.Equal((Now, Now), (wentOffline.OccurredAt, wentOffline.ReceivedAt)); // server fact, server time
        Assert.Equal(Connectivity.Online, (await LoadAsync(recent)).Connectivity);
    }

    [Fact]
    public async Task Marking_offline_increments_the_version()
    {
        var silent = await OnlineVehicleLastSeenAsync(TimeSpan.FromMinutes(5));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var before = await db.VehicleStates.Where(s => s.VehicleId == silent).Select(s => s.Version).SingleAsync();

        await RunMonitorAsync();

        Assert.Equal(before + 1, await db.VehicleStates.Where(s => s.VehicleId == silent).Select(s => s.Version).SingleAsync());
    }

    [Fact]
    public async Task Running_again_writes_no_second_event()
    {
        var silent = await OnlineVehicleLastSeenAsync(TimeSpan.FromMinutes(5));

        await RunMonitorAsync();
        await RunMonitorAsync();

        Assert.Single((await LoadAsync(silent)).Events, e => e.Type == VehicleEventType.WentOffline);
    }

    [Fact]
    public async Task Next_message_brings_the_vehicle_back_online()
    {
        var silent = await OnlineVehicleLastSeenAsync(TimeSpan.FromMinutes(2));
        await RunMonitorAsync();
        var code = await CodeOfAsync(silent);

        await TestIngest.TelemetryAsync(_factory, code, ts: Now);

        var (connectivity, events) = await LoadAsync(silent);
        Assert.Equal(Connectivity.Online, connectivity);
        Assert.Single(events, e => e.Type == VehicleEventType.CameOnline);
    }

    private async Task<string> CodeOfAsync(Guid id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Vehicles.Where(v => v.Id == id).Select(v => v.Code).SingleAsync();
    }
}

// The BackgroundService itself: its timer runs on the injected TimeProvider, so advancing the fake
// clock makes it tick, and the result is pushed to SignalR clients.
[Collection("Api")]
public class OfflineMonitorLoopTests(ApiFixture api) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private ApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new ApiFactory(api.ConnectionString,
            new Dictionary<string, string?>
            {
                ["Realtime:OfflineMonitorEnabled"] = "true",
                // 60 s interval: longer than the test's real-time wait (10 s), so only the fake clock can
                // make the timer fire. (With a short interval a real-clock timer would also pass.)
                ["Realtime:OfflineCheckIntervalSeconds"] = "60",
                ["Realtime:OfflineAfterSeconds"] = "60",
            },
            s => s.AddSingleton<TimeProvider>(_clock));
        _ = _factory.Server; // starts the hosted services, which creates the monitor's timer
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _factory.DisposeAsync().AsTask();

    [Fact]
    public async Task Timer_on_the_fake_clock_marks_a_silent_vehicle_offline_and_pushes_it()
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var vehicle = await api.CreateVehicleAsync("Ankara", s =>
        {
            s.Connectivity = Connectivity.Online;
            s.LastSeenAt = now;
        });
        await using var viewer = await HubClient.ConnectAsync(_factory, TestJwt.Create(await api.GetUserIdAsync(Personas.ViewerAnkara)));

        // Two ticks on the fake clock, no real waiting: at +60 s the vehicle is exactly at the limit
        // (not yet offline), at +120 s it has been silent for longer than 60 s.
        _clock.Advance(TimeSpan.FromSeconds(60));
        _clock.Advance(TimeSpan.FromSeconds(60));

        var change = await HubClient.WaitForAsync(viewer.ConnectivityChanges, e => e.GetProperty("vehicleId").GetGuid() == vehicle, "ConnectivityChanged from the offline monitor");
        Assert.Equal("Offline", change.GetProperty("connectivity").GetString());
    }
}
