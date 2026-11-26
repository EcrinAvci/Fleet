using System.Net;
using System.Text.Json;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Tests.Infrastructure;

namespace FleetMonitor.Api.Tests.Vehicles;

[Collection("Api")]
public class VehicleDetailTests(ApiFixture api)
{
    private Task<Guid> CreateVehicleWithDataAsync(string fleet) =>
        api.CreateVehicleAsync(fleet, s =>
        {
            s.Status = VehicleStatus.Active;
            s.Connectivity = Connectivity.Online;
            s.Lat = 41.01;
            s.Lon = 28.98;
            s.BatteryPct = 76;
            s.AltitudeM = 120.5;
            s.SpeedMps = 12.3;
            s.HeadingDeg = 270;
            s.Extra = JsonDocument.Parse("""{"motorTempC":48.2}""");
            s.LastSeenAt = s.LastTelemetryAt = DateTime.UtcNow;
        });

    [Fact]
    public async Task Viewer_in_own_fleet_gets_summary_without_full_telemetry_keys()
    {
        var vehicle = await CreateVehicleWithDataAsync("Ankara");
        using var client = await api.ClientForAsync(Personas.ViewerAnkara);

        var response = await client.GetAsync($"/api/vehicles/{vehicle}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = await response.ReadJsonAsync();
        Assert.Equal(76, dto.GetProperty("batteryPct").GetDouble());
        Assert.True(dto.TryGetProperty("lastTelemetryAt", out _));
        Assert.True(dto.TryGetProperty("version", out _)); // the merge key is in the summary shape too
        JsonAssert.HasNoFullTelemetryKeys(dto);
    }

    [Fact]
    public async Task Viewer_in_other_fleet_gets_404()
    {
        var vehicle = await CreateVehicleWithDataAsync("Istanbul");
        using var client = await api.ClientForAsync(Personas.ViewerAnkara);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/vehicles/{vehicle}")).StatusCode);
    }

    [Fact]
    public async Task Operator_gets_full_telemetry()
    {
        var vehicle = await CreateVehicleWithDataAsync("Istanbul");
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        var dto = await (await client.GetAsync($"/api/vehicles/{vehicle}")).ReadJsonAsync();

        JsonAssert.HasFullTelemetryKeys(dto);
        Assert.Equal(120.5, dto.GetProperty("altitudeM").GetDouble());
        Assert.Equal(48.2, dto.GetProperty("extra").GetProperty("motorTempC").GetDouble());
        Assert.Equal("Active", dto.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Operator_in_other_fleet_gets_404()
    {
        var vehicle = await CreateVehicleWithDataAsync("Ankara");
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/vehicles/{vehicle}")).StatusCode);
    }

    [Fact]
    public async Task Admin_gets_full_telemetry_in_any_fleet()
    {
        var vehicle = await CreateVehicleWithDataAsync("Ankara");
        using var client = await api.ClientForAsync(Personas.Admin);

        var response = await client.GetAsync($"/api/vehicles/{vehicle}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonAssert.HasFullTelemetryKeys(await response.ReadJsonAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("/track")]
    [InlineData("/events")]
    public async Task Invisible_and_nonexistent_vehicles_get_byte_identical_404s(string suffix)
    {
        var invisibleVehicle = await CreateVehicleWithDataAsync("Istanbul");
        using var client = await api.ClientForAsync(Personas.ViewerAnkara);

        var invisible = await client.GetAsync($"/api/vehicles/{invisibleVehicle}{suffix}");
        var nonexistent = await client.GetAsync($"/api/vehicles/{Guid.NewGuid()}{suffix}");
        var malformed = await client.GetAsync($"/api/vehicles/not-a-guid{suffix}");

        Assert.Equal(HttpStatusCode.NotFound, invisible.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, nonexistent.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);

        var invisibleBody = await invisible.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(invisibleBody);
        Assert.Equal(invisibleBody, await nonexistent.Content.ReadAsByteArrayAsync());
        Assert.Equal(invisibleBody, await malformed.Content.ReadAsByteArrayAsync());
        Assert.Equal(invisible.Content.Headers.ContentType, nonexistent.Content.Headers.ContentType);
    }
}
