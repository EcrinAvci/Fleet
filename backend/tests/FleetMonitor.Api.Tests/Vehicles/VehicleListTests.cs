using System.Net;
using System.Text.Json;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Tests.Infrastructure;

namespace FleetMonitor.Api.Tests.Vehicles;

[Collection("Api")]
public class VehicleListTests(ApiFixture api)
{
    private static IEnumerable<string> FleetNames(JsonElement list) =>
        list.EnumerateArray().Select(v => v.GetProperty("fleetName").GetString()!).Distinct();

    [Fact]
    public async Task Viewer_lists_only_own_fleet_with_summary_payload()
    {
        using var client = await api.ClientForAsync(Personas.ViewerAnkara);

        var response = await client.GetAsync("/api/vehicles");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await response.ReadJsonAsync();
        Assert.Equal(["Ankara"], FleetNames(list));
        Assert.Contains(list.EnumerateArray(), v => v.GetProperty("code").GetString() == "DRN-ANK-01");
        Assert.All(list.EnumerateArray(), JsonAssert.HasNoFullTelemetryKeys);
    }

    [Fact]
    public async Task Viewer_filtering_on_another_fleet_gets_an_empty_list()
    {
        using var client = await api.ClientForAsync(Personas.ViewerAnkara);
        var istanbulId = await api.GetFleetIdAsync("Istanbul");

        var otherFleet = await (await client.GetAsync($"/api/vehicles?fleetId={istanbulId}")).ReadJsonAsync();
        var unknownFleet = await (await client.GetAsync($"/api/vehicles?fleetId={Guid.NewGuid()}")).ReadJsonAsync();

        Assert.Equal(0, otherFleet.GetArrayLength());
        Assert.Equal(0, unknownFleet.GetArrayLength());
    }

    [Fact]
    public async Task Operator_lists_only_own_fleet_with_full_payload()
    {
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        var list = await (await client.GetAsync("/api/vehicles")).ReadJsonAsync();

        Assert.Equal(["Istanbul"], FleetNames(list));
        Assert.All(list.EnumerateArray(), JsonAssert.HasFullTelemetryKeys);
    }

    [Fact]
    public async Task Admin_lists_all_fleets_with_full_payload()
    {
        using var client = await api.ClientForAsync(Personas.Admin);

        var list = await (await client.GetAsync("/api/vehicles")).ReadJsonAsync();

        Assert.Equal(["Ankara", "Istanbul"], FleetNames(list).Order());
        Assert.All(list.EnumerateArray(), JsonAssert.HasFullTelemetryKeys);
    }

    [Fact]
    public async Task Fleet_filter_narrows_to_that_fleet()
    {
        using var client = await api.ClientForAsync(Personas.OperatorAll);
        var ankaraId = await api.GetFleetIdAsync("Ankara");

        var list = await (await client.GetAsync($"/api/vehicles?fleetId={ankaraId}")).ReadJsonAsync();

        Assert.Equal(["Ankara"], FleetNames(list));
    }

    [Fact]
    public async Task Status_and_connectivity_filters_apply()
    {
        var faulty = await api.CreateVehicleAsync("Istanbul", s => { s.Status = VehicleStatus.Fault; s.Connectivity = Connectivity.Online; });
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        var byStatus = await (await client.GetAsync("/api/vehicles?status=Fault")).ReadJsonAsync();
        var byConnectivity = await (await client.GetAsync("/api/vehicles?connectivity=online")).ReadJsonAsync();

        Assert.Contains(byStatus.EnumerateArray(), v => v.GetProperty("id").GetGuid() == faulty);
        Assert.All(byStatus.EnumerateArray(), v => Assert.Equal("Fault", v.GetProperty("status").GetString()));
        Assert.Contains(byConnectivity.EnumerateArray(), v => v.GetProperty("id").GetGuid() == faulty);
        Assert.All(byConnectivity.EnumerateArray(), v => Assert.Equal("Online", v.GetProperty("connectivity").GetString()));
    }

    [Theory]
    [InlineData("status=Flying")]
    [InlineData("status=1")]
    [InlineData("connectivity=Sometimes")]
    public async Task Invalid_filter_value_returns_400(string query)
    {
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);

        var response = await client.GetAsync($"/api/vehicles?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Vehicle_without_telemetry_has_null_state_fields()
    {
        using var client = await api.ClientForAsync(Personas.OperatorIstanbul);
        var vehicle = await api.CreateVehicleAsync("Istanbul");

        var dto = await (await client.GetAsync($"/api/vehicles/{vehicle}")).ReadJsonAsync();

        Assert.Equal("Offline", dto.GetProperty("connectivity").GetString());
        Assert.Equal(0, dto.GetProperty("version").GetInt64());
        foreach (var key in new[] { "status", "lat", "lon", "batteryPct", "lastSeenAt", "lastTelemetryAt" })
            Assert.Equal(JsonValueKind.Null, dto.GetProperty(key).ValueKind);
    }

    [Fact]
    public async Task Request_without_token_returns_401()
    {
        using var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/vehicles")).StatusCode);
    }
}
