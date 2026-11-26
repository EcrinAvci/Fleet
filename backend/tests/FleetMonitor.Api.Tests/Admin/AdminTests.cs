using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetMonitor.Api.Modules.Access;
using FleetMonitor.Api.Tests.Infrastructure;

namespace FleetMonitor.Api.Tests.Admin;

[Collection("Api")]
public class AdminTests(ApiFixture api)
{
    private static string NewCode() => $"ADM-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    // ---- non-admins ----

    [Theory]
    [InlineData(Personas.ViewerAnkara)]
    [InlineData(Personas.OperatorIstanbul)]
    [InlineData(Personas.OperatorAll)]
    public async Task Non_admins_get_403_on_every_admin_endpoint(string email)
    {
        using var client = await api.ClientForAsync(email);
        var someUser = await api.GetUserIdAsync(Personas.ViewerAnkara);
        var fleet = await api.GetFleetIdAsync("Ankara");

        var list = await client.GetAsync("/api/admin/users");
        var replace = await client.PutAsJsonAsync($"/api/admin/users/{someUser}/fleets", new { fleetIds = new[] { fleet } });
        var create = await client.PostAsJsonAsync("/api/admin/vehicles", new { code = NewCode(), name = "x", fleetId = fleet });

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, replace.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Anonymous_gets_401_on_admin_endpoints()
    {
        using var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/users")).StatusCode);
    }

    [Fact]
    public async Task Admin_role_claim_in_token_does_not_grant_admin()
    {
        var viewerId = await api.GetUserIdAsync(Personas.ViewerAnkara);
        using var client = api.CreateClient().WithBearer(TestJwt.Create(viewerId, roleClaim: Roles.Admin));

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/users")).StatusCode);
    }

    // ---- GET /admin/users ----

    [Fact]
    public async Task Admin_lists_users_with_role_and_assigned_fleets()
    {
        using var client = await api.ClientForAsync(Personas.Admin);

        var users = await (await client.GetAsync("/api/admin/users")).ReadJsonAsync();

        JsonElement User(string email) => users.EnumerateArray().Single(u => u.GetProperty("email").GetString() == email);
        Assert.Equal("Operator", User(Personas.OperatorAll).GetProperty("role").GetString());
        Assert.Equal(["Ankara", "Istanbul"], User(Personas.OperatorAll).GetProperty("fleets").EnumerateArray().Select(f => f.GetProperty("name").GetString()));
        Assert.Equal("Viewer", User(Personas.ViewerAnkara).GetProperty("role").GetString());
        Assert.False(User(Personas.ViewerAnkara).GetProperty("lockedOut").GetBoolean());
    }

    // ---- PUT /admin/users/{id}/fleets ----

    [Fact]
    public async Task Replacing_fleets_changes_what_the_user_sees_immediately()
    {
        var user = await api.CreateUserAsync(Roles.Viewer, "Ankara");
        using var admin = await api.ClientForAsync(Personas.Admin);
        using var userClient = api.ClientFor(user);
        var istanbul = await api.GetFleetIdAsync("Istanbul");

        var response = await admin.PutAsJsonAsync($"/api/admin/users/{user.Id}/fleets", new { fleetIds = new[] { istanbul, istanbul } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Istanbul"], (await response.ReadJsonAsync()).GetProperty("fleets").EnumerateArray().Select(f => f.GetProperty("name").GetString()));
        var visible = await (await userClient.GetAsync("/api/vehicles")).ReadJsonAsync();
        Assert.All(visible.EnumerateArray(), v => Assert.Equal("Istanbul", v.GetProperty("fleetName").GetString()));
    }

    [Fact]
    public async Task Replacing_with_an_empty_list_removes_all_assignments()
    {
        var user = await api.CreateUserAsync(Roles.Operator, "Ankara", "Istanbul");
        using var admin = await api.ClientForAsync(Personas.Admin);

        var response = await admin.PutAsJsonAsync($"/api/admin/users/{user.Id}/fleets", new { fleetIds = Array.Empty<Guid>() });

        Assert.Equal(0, (await response.ReadJsonAsync()).GetProperty("fleets").GetArrayLength());
    }

    [Fact]
    public async Task Replacing_fleets_validates_input()
    {
        var user = await api.CreateUserAsync(Roles.Viewer, "Ankara");
        using var admin = await api.ClientForAsync(Personas.Admin);

        var unknownFleet = await admin.PutAsJsonAsync($"/api/admin/users/{user.Id}/fleets", new { fleetIds = new[] { Guid.NewGuid() } });
        var missingList = await admin.PutAsJsonAsync($"/api/admin/users/{user.Id}/fleets", new { });
        var unknownUser = await admin.PutAsJsonAsync($"/api/admin/users/{Guid.NewGuid()}/fleets", new { fleetIds = Array.Empty<Guid>() });

        Assert.Equal(HttpStatusCode.BadRequest, unknownFleet.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingList.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownUser.StatusCode);
    }

    // ---- POST /admin/vehicles ----

    [Fact]
    public async Task Admin_registers_a_vehicle_that_starts_offline_without_data()
    {
        using var admin = await api.ClientForAsync(Personas.Admin);
        using var viewer = await api.ClientForAsync(Personas.ViewerAnkara);
        var ankara = await api.GetFleetIdAsync("Ankara");
        var code = NewCode();

        var response = await admin.PostAsJsonAsync("/api/admin/vehicles", new { code, name = "New drone", fleetId = ankara });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.ReadJsonAsync();
        Assert.Equal(code, created.GetProperty("code").GetString());
        Assert.Equal("Offline", created.GetProperty("connectivity").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("status").ValueKind);
        Assert.Equal($"/api/vehicles/{created.GetProperty("id").GetGuid()}", response.Headers.Location?.ToString());

        // A viewer of that fleet sees it right away.
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync(response.Headers.Location)).StatusCode);
    }

    [Fact]
    public async Task Duplicate_code_returns_409()
    {
        using var admin = await api.ClientForAsync(Personas.Admin);
        var ankara = await api.GetFleetIdAsync("Ankara");

        var response = await admin.PostAsJsonAsync("/api/admin/vehicles", new { code = "DRN-ANK-01", name = "Dup", fleetId = ankara });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("DRN/01")]    // would break the MQTT topic
    [InlineData("DRN-#")]
    [InlineData("drn-01")]    // lower case
    [InlineData("AB")]        // too short
    public async Task Invalid_code_returns_400(string code)
    {
        using var admin = await api.ClientForAsync(Personas.Admin);
        var ankara = await api.GetFleetIdAsync("Ankara");

        var response = await admin.PostAsJsonAsync("/api/admin/vehicles", new { code, name = "x", fleetId = ankara });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_fleet_or_missing_name_returns_400()
    {
        using var admin = await api.ClientForAsync(Personas.Admin);
        var ankara = await api.GetFleetIdAsync("Ankara");

        var unknownFleet = await admin.PostAsJsonAsync("/api/admin/vehicles", new { code = NewCode(), name = "x", fleetId = Guid.NewGuid() });
        var missingName = await admin.PostAsJsonAsync("/api/admin/vehicles", new { code = NewCode(), fleetId = ankara });

        Assert.Equal(HttpStatusCode.BadRequest, unknownFleet.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingName.StatusCode);
    }
}
