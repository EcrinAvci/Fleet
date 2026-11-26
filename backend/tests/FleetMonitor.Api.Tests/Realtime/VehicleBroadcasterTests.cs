using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Realtime;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FleetMonitor.Api.Tests.Realtime;

[Collection("Api")]
public class VehicleBroadcasterTests(ApiFixture api) : IAsyncLifetime
{
    private ApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new ApiFactory(api.ConnectionString, new Dictionary<string, string?> { ["Realtime:BroadcastQueueCapacity"] = "10" });
        _ = _factory.Services;
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _factory.DisposeAsync().AsTask();

    [Fact]
    public void Publishing_never_waits_even_when_the_queue_is_full()
    {
        var publisher = _factory.Services.GetRequiredService<IVehicleChangePublisher>();
        var fleet = Guid.NewGuid();

        // 1,000 changes into a queue of 10: the ingest consumer must never be held up by broadcasting.
        var tasks = Enumerable.Range(0, 1_000)
            .Select(_ => publisher.PublishConnectivityChangedAsync(
                new VehicleConnectivityChanged(Guid.NewGuid(), fleet, Connectivity.Offline, DateTime.UtcNow, Version: 1), CancellationToken.None))
            .ToList();

        Assert.All(tasks, t => Assert.True(t.IsCompletedSuccessfully)); // returned synchronously, no exception
    }
}
