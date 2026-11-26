using System.Net;
using FleetMonitor.Api.Tests.Infrastructure;

namespace FleetMonitor.Api.Tests.Vehicles;

[Collection("Api")]
public class TrackTests(ApiFixture api)
{
    private static string Iso(DateTime t) => t.ToString("O"); // UTC -> "...Z", no '+' to escape

    [Fact]
    public async Task Viewer_in_own_fleet_gets_403()
    {
        var vehicle = await api.CreateVehicleAsync("Ankara");
        using var client = await api.ClientForAsync(Personas.ViewerAnkara);

        var response = await client.GetAsync($"/api/vehicles/{vehicle}/track");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Viewer_in_other_fleet_gets_404_not_403()
    {
        var vehicle = await api.CreateVehicleAsync("Istanbul");
        using var client = await api.ClientForAsync(Personas.ViewerAnkara);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/vehicles/{vehicle}/track")).StatusCode);
    }

    [Fact]
    public async Task Operator_in_other_fleet_gets_404()
    {
        var vehicle = await api.CreateVehicleAsync("Ankara");
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/vehicles/{vehicle}/track")).StatusCode);
    }

    [Fact]
    public async Task Operator_gets_last_60_minutes_by_default_in_ascending_order()
    {
        var now = DateTime.UtcNow;
        var vehicle = await api.CreateVehicleAsync("Istanbul");
        await api.AddTelemetryAsync(vehicle, [now.AddMinutes(-1), now.AddMinutes(-90), now.AddMinutes(-30)]);
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        var track = await (await client.GetAsync($"/api/vehicles/{vehicle}/track")).ReadJsonAsync();

        var times = track.GetProperty("points").EnumerateArray().Select(p => p.GetProperty("recordedAt").GetDateTime()).ToList();
        Assert.Equal(2, times.Count); // the 90-minute-old point is outside the default window
        Assert.True(times[0] < times[1]);
        Assert.False(track.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task Admin_gets_track_for_explicit_window_in_any_fleet()
    {
        var t0 = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
        var vehicle = await api.CreateVehicleAsync("Ankara");
        await api.AddTelemetryAsync(vehicle, [t0, t0.AddMinutes(10), t0.AddMinutes(20), t0.AddHours(5)]);
        using var client = await api.ClientForAsync(Personas.Admin);

        var response = await client.GetAsync($"/api/vehicles/{vehicle}/track?from={Iso(t0)}&to={Iso(t0.AddMinutes(20))}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, (await response.ReadJsonAsync()).GetProperty("points").GetArrayLength()); // both ends inclusive
    }

    [Fact]
    public async Task More_than_5000_points_returns_the_newest_5000_ascending_and_truncated()
    {
        var t0 = new DateTime(2026, 11, 21, 8, 0, 0, DateTimeKind.Utc);
        var vehicle = await api.CreateVehicleAsync("Istanbul");
        await api.AddTelemetryAsync(vehicle, Enumerable.Range(0, 5_005).Select(i => t0.AddSeconds(i)));
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        var track = await (await client.GetAsync($"/api/vehicles/{vehicle}/track?from={Iso(t0)}&to={Iso(t0.AddHours(2))}")).ReadJsonAsync();

        var points = track.GetProperty("points").EnumerateArray().Select(p => p.GetProperty("recordedAt").GetDateTime().ToUniversalTime()).ToList();
        Assert.True(track.GetProperty("truncated").GetBoolean());
        Assert.Equal(5_000, points.Count);
        Assert.Equal(t0.AddSeconds(5), points[0]);           // the 5 oldest were dropped
        Assert.Equal(t0.AddSeconds(5_004), points[^1]);      // the newest is kept, last
        Assert.True(points.Zip(points.Skip(1)).All(p => p.First < p.Second));
    }

    [Theory]
    [InlineData("from=2026-11-20T10:00:00Z&to=2026-11-20T10:00:00Z")]  // from == to
    [InlineData("from=2026-11-20T11:00:00Z&to=2026-11-20T10:00:00Z")]  // from > to
    [InlineData("from=2026-11-20T10:00:00Z&to=2026-11-21T10:00:01Z")]  // > 24 h
    [InlineData("from=yesterday")]                                     // unparseable
    public async Task Invalid_window_returns_400(string query)
    {
        var vehicle = await api.CreateVehicleAsync("Istanbul");
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/vehicles/{vehicle}/track?{query}")).StatusCode);
    }
}
