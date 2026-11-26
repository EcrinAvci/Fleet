using System.Net;
using FleetMonitor.Api.Tests.Infrastructure;

namespace FleetMonitor.Api.Tests.Vehicles;

[Collection("Api")]
public class EventsTests(ApiFixture api)
{
    private async Task<Guid> CreateVehicleWithEventsAsync(string fleet, int count)
    {
        var vehicle = await api.CreateVehicleAsync(fleet);
        var t0 = new DateTime(2026, 11, 22, 9, 0, 0, DateTimeKind.Utc);
        await api.AddEventsAsync(vehicle, Enumerable.Range(0, count).Select(i => t0.AddMinutes(i)));
        return vehicle;
    }

    [Fact]
    public async Task Viewer_in_own_fleet_gets_403()
    {
        var vehicle = await CreateVehicleWithEventsAsync("Ankara", 3);
        using var client = await api.ClientForAsync(Personas.ViewerAnkara);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/vehicles/{vehicle}/events")).StatusCode);
    }

    [Fact]
    public async Task Viewer_in_other_fleet_gets_404_not_403()
    {
        var vehicle = await CreateVehicleWithEventsAsync("Istanbul", 3);
        using var client = await api.ClientForAsync(Personas.ViewerAnkara);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/vehicles/{vehicle}/events")).StatusCode);
    }

    [Fact]
    public async Task Operator_in_other_fleet_gets_404()
    {
        var vehicle = await CreateVehicleWithEventsAsync("Ankara", 3);
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/vehicles/{vehicle}/events")).StatusCode);
    }

    [Fact]
    public async Task Operator_gets_newest_50_by_default()
    {
        var vehicle = await CreateVehicleWithEventsAsync("Istanbul", 60);
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        var events = await (await client.GetAsync($"/api/vehicles/{vehicle}/events")).ReadJsonAsync();

        var times = events.EnumerateArray().Select(e => e.GetProperty("occurredAt").GetDateTime()).ToList();
        Assert.Equal(50, times.Count);
        Assert.True(times.Zip(times.Skip(1)).All(p => p.First > p.Second)); // newest first
        Assert.Equal("StatusChanged", events[0].GetProperty("type").GetString());
    }

    [Fact]
    public async Task Admin_gets_events_with_limit_in_any_fleet()
    {
        var vehicle = await CreateVehicleWithEventsAsync("Ankara", 10);
        using var client = await api.ClientForAsync(Personas.Admin);

        var events = await (await client.GetAsync($"/api/vehicles/{vehicle}/events?limit=5")).ReadJsonAsync();

        Assert.Equal(5, events.GetArrayLength());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(201)]
    public async Task Limit_out_of_range_returns_400(int limit)
    {
        var vehicle = await CreateVehicleWithEventsAsync("Istanbul", 1);
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/vehicles/{vehicle}/events?limit={limit}")).StatusCode);
    }
}
