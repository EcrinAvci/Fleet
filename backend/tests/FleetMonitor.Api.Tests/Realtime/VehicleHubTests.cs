using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetMonitor.Api.Modules.Access;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace FleetMonitor.Api.Tests.Realtime;

// Real HubConnections against the test server; changes go in through IngestHandler, as from MQTT.
//
// Ordering trick for "receives nothing from X": the broadcaster sends in order, so the test feeds the
// forbidden change first and an allowed one second. Once the allowed one has arrived, anything from
// the first one would already have arrived too.
[Collection("Api")]
public class VehicleHubTests(ApiFixture api)
{
    private ApiFactory Factory => api.Factory;

    private static Guid IdOf(JsonElement e) => e.GetProperty("id").GetGuid();

    private async Task<HubClient> ConnectAsync(string email) =>
        await HubClient.ConnectAsync(Factory, TestJwt.Create(await api.GetUserIdAsync(email)));

    [Fact]
    public async Task Ankara_viewer_receives_nothing_from_Istanbul_and_only_summary_payloads()
    {
        var istanbul = await api.CreateTestVehicleAsync("Istanbul");
        var ankara = await api.CreateTestVehicleAsync("Ankara");
        await using var viewer = await ConnectAsync(Personas.ViewerAnkara);

        await TestIngest.TelemetryAsync(Factory, istanbul.Code);   // must not arrive
        await TestIngest.LastWillAsync(Factory, istanbul.Code);    // must not arrive
        await TestIngest.TelemetryAsync(Factory, ankara.Code);     // must arrive

        var update = await HubClient.WaitForAsync(viewer.VehicleUpdates, e => IdOf(e) == ankara.Id, "the Ankara update");
        JsonAssert.HasNoFullTelemetryKeys(update);
        Assert.Equal(76, update.GetProperty("batteryPct").GetDouble());
        Assert.True(update.TryGetProperty("lastTelemetryAt", out _));
        Assert.DoesNotContain(viewer.VehicleUpdates, e => IdOf(e) == istanbul.Id);
        Assert.DoesNotContain(viewer.ConnectivityChanges, e => e.GetProperty("vehicleId").GetGuid() == istanbul.Id);
        Assert.All(viewer.VehicleUpdates, JsonAssert.HasNoFullTelemetryKeys);
        Assert.All(viewer.VehicleUpdates, e => Assert.Equal("Ankara", e.GetProperty("fleetName").GetString()));
    }

    [Fact]
    public async Task Operator_receives_full_payloads_for_own_fleet_only()
    {
        var ankara = await api.CreateTestVehicleAsync("Ankara");
        var istanbul = await api.CreateTestVehicleAsync("Istanbul");
        await using var op = await ConnectAsync(Personas.OperatorIstanbul);

        await TestIngest.TelemetryAsync(Factory, ankara.Code);
        await TestIngest.TelemetryAsync(Factory, istanbul.Code);

        var update = await HubClient.WaitForAsync(op.VehicleUpdates, e => IdOf(e) == istanbul.Id, "the Istanbul update");
        JsonAssert.HasFullTelemetryKeys(update);
        Assert.Equal(48.2, update.GetProperty("extra").GetProperty("motorTempC").GetDouble());
        Assert.DoesNotContain(op.VehicleUpdates, e => IdOf(e) == ankara.Id);
    }

    [Fact]
    public async Task Admin_receives_full_payloads_from_all_fleets()
    {
        var ankara = await api.CreateTestVehicleAsync("Ankara");
        var istanbul = await api.CreateTestVehicleAsync("Istanbul");
        await using var admin = await ConnectAsync(Personas.Admin);

        await TestIngest.TelemetryAsync(Factory, ankara.Code);
        await TestIngest.TelemetryAsync(Factory, istanbul.Code);

        JsonAssert.HasFullTelemetryKeys(await HubClient.WaitForAsync(admin.VehicleUpdates, e => IdOf(e) == ankara.Id, "Ankara"));
        JsonAssert.HasFullTelemetryKeys(await HubClient.WaitForAsync(admin.VehicleUpdates, e => IdOf(e) == istanbul.Id, "Istanbul"));
    }

    [Fact]
    public async Task Last_Will_is_pushed_as_ConnectivityChanged_with_a_higher_version()
    {
        var ankara = await api.CreateTestVehicleAsync("Ankara");
        await using var viewer = await ConnectAsync(Personas.ViewerAnkara);
        await TestIngest.TelemetryAsync(Factory, ankara.Code); // Online
        var updated = await HubClient.WaitForAsync(viewer.VehicleUpdates, e => IdOf(e) == ankara.Id, "VehicleUpdated");

        await TestIngest.LastWillAsync(Factory, ankara.Code);

        var change = await HubClient.WaitForAsync(viewer.ConnectivityChanges, e => e.GetProperty("vehicleId").GetGuid() == ankara.Id, "ConnectivityChanged");
        Assert.Equal("Offline", change.GetProperty("connectivity").GetString());
        Assert.Equal(JsonValueKind.String, change.GetProperty("lastSeenAt").ValueKind);
        // The push supersedes the earlier update even though lastTelemetryAt did not change ...
        Assert.True(change.GetProperty("version").GetInt64() > updated.GetProperty("version").GetInt64());
        // ... and a REST snapshot read now has the same version, so "apply if newer" never reverts it.
        using var rest = await api.ClientForAsync(Personas.ViewerAnkara);
        var snapshot = await (await rest.GetAsync($"/api/vehicles/{ankara.Id}")).ReadJsonAsync();
        Assert.Equal(change.GetProperty("version").GetInt64(), snapshot.GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task Works_over_WebSockets_with_the_token_in_the_query_string()
    {
        // The app uses WebSockets, where the token can only travel in the query string.
        var ankara = await api.CreateTestVehicleAsync("Ankara");
        var token = TestJwt.Create(await api.GetUserIdAsync(Personas.ViewerAnkara));
        await using var viewer = HubClient.CreateWebSockets(Factory, token);
        await viewer.Connection.StartAsync();
        await viewer.WaitForSubscribedAsync();

        await TestIngest.TelemetryAsync(Factory, ankara.Code);

        var update = await HubClient.WaitForAsync(viewer.VehicleUpdates, e => IdOf(e) == ankara.Id, "the Ankara update over WebSockets");
        JsonAssert.HasNoFullTelemetryKeys(update);
    }

    [Theory]
    [InlineData(Personas.ViewerAnkara, "summary", new[] { "Ankara" })]
    [InlineData(Personas.OperatorAll, "full", new[] { "Ankara", "Istanbul" })]
    [InlineData(Personas.Admin, "full", new[] { "Ankara", "Istanbul" })]
    public async Task Server_decides_the_groups_and_announces_them(string email, string shape, string[] fleets)
    {
        await using var client = await ConnectAsync(email);

        var subscribed = await client.WaitForSubscribedAsync();

        Assert.Equal(shape, subscribed.GetProperty("shape").GetString());
        Assert.Equal(fleets, subscribed.GetProperty("fleets").EnumerateArray().Select(f => f.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task Clients_cannot_call_hub_methods_to_join_groups()
    {
        await using var viewer = await ConnectAsync(Personas.ViewerAnkara);
        var istanbul = await api.GetFleetIdAsync("Istanbul");

        await Assert.ThrowsAsync<HubException>(() => viewer.Connection.InvokeAsync("AddToGroupAsync", $"fleet:{istanbul}:full"));
    }

    [Fact]
    public async Task Connection_without_token_is_rejected()
    {
        await using var anonymous = HubClient.Create(Factory, accessToken: "");

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => anonymous.Connection.StartAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
    }

    [Fact]
    public async Task User_without_role_is_disconnected()
    {
        var user = await api.CreateUserAsync(role: null);
        await using var client = HubClient.Create(Factory, TestJwt.Create(user.Id));

        await client.Connection.StartAsync();

        Assert.True(await client.WaitForClosedAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Query_string_token_is_accepted_for_the_hub_only()
    {
        var token = TestJwt.Create(await api.GetUserIdAsync(Personas.ViewerAnkara));
        using var http = api.CreateClient();

        var hub = await http.PostAsync($"/hubs/vehicles/negotiate?negotiateVersion=1&access_token={token}", null);
        var rest = await http.GetAsync($"/api/me?access_token={token}");

        Assert.Equal(HttpStatusCode.OK, hub.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, rest.StatusCode);
    }

    [Fact]
    public async Task Connection_is_closed_when_the_access_token_expires()
    {
        // JwtBearer accepts the token for 30 s past expiry (clock skew), so a close within a few seconds
        // can only come from CloseOnAuthenticationExpiration.
        var token = TestJwt.Create(await api.GetUserIdAsync(Personas.ViewerAnkara), lifetime: TimeSpan.FromSeconds(3));
        await using var client = await HubClient.ConnectAsync(Factory, token);

        Assert.True(await client.WaitForClosedAsync(TimeSpan.FromSeconds(15)), "connection should close soon after the token expires");
    }

    [Fact]
    public async Task Removing_a_fleet_closes_the_connection_and_the_reconnect_gets_the_new_groups()
    {
        var user = await api.CreateUserAsync(Roles.Viewer, "Ankara");
        var token = TestJwt.Create(user.Id);
        var ankara = await api.CreateTestVehicleAsync("Ankara");
        var istanbul = await api.CreateTestVehicleAsync("Istanbul");
        using var admin = await api.ClientForAsync(Personas.Admin);
        await using var before = await HubClient.ConnectAsync(Factory, token);

        var response = await admin.PutAsJsonAsync($"/api/admin/users/{user.Id}/fleets",
            new { fleetIds = new[] { await api.GetFleetIdAsync("Istanbul") } });
        response.EnsureSuccessStatusCode();

        // 1. The open connection is closed by the server.
        Assert.True(await before.WaitForClosedAsync(TimeSpan.FromSeconds(10)), "connection should be aborted after the fleet change");

        // 2. The client reconnects (as the app does) and only gets the new fleet.
        await using var after = await HubClient.ConnectAsync(Factory, token);
        var subscribed = await after.WaitForSubscribedAsync();
        Assert.Equal(["Istanbul"], subscribed.GetProperty("fleets").EnumerateArray().Select(f => f.GetProperty("name").GetString()));

        await TestIngest.TelemetryAsync(Factory, ankara.Code);    // removed fleet: must not arrive
        await TestIngest.TelemetryAsync(Factory, istanbul.Code);  // new fleet: must arrive
        await HubClient.WaitForAsync(after.VehicleUpdates, e => IdOf(e) == istanbul.Id, "the Istanbul update");
        Assert.DoesNotContain(after.VehicleUpdates, e => IdOf(e) == ankara.Id);
        Assert.DoesNotContain(before.VehicleUpdates, e => IdOf(e) == ankara.Id);
    }

    [Fact]
    public async Task Unchanged_fleet_assignment_keeps_the_connection_open()
    {
        var user = await api.CreateUserAsync(Roles.Viewer, "Ankara");
        using var admin = await api.ClientForAsync(Personas.Admin);
        await using var client = await HubClient.ConnectAsync(Factory, TestJwt.Create(user.Id));

        await admin.PutAsJsonAsync($"/api/admin/users/{user.Id}/fleets", new { fleetIds = new[] { await api.GetFleetIdAsync("Ankara") } });

        Assert.False(await client.WaitForClosedAsync(TimeSpan.FromSeconds(2)));
    }
}
