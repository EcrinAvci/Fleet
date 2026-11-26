using System.Net;
using System.Net.Http.Json;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Modules.Access;
using FleetMonitor.Api.Modules.Auth;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetMonitor.Api.Tests.Auth;

[Collection("Api")]
public class MeTests(ApiFixture api)
{
    private async Task<(HttpStatusCode Status, MeResponse? Body)> GetMeAsync(string token)
    {
        using var client = api.CreateClient().WithBearer(token);
        var response = await client.GetAsync("/api/me");
        return (response.StatusCode,
            response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<MeResponse>() : null);
    }

    [Fact]
    public async Task Me_returns_role_and_fleets_from_the_database()
    {
        var userId = await api.GetUserIdAsync("operator.all@demo.local");

        var (status, me) = await GetMeAsync(TestJwt.Create(userId));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(Roles.Operator, me!.Role);
        Assert.Equal(["Ankara", "Istanbul"], me.Fleets.Select(f => f.Name));
    }

    [Fact]
    public async Task Admin_sees_all_fleets_without_assignments()
    {
        var userId = await api.GetUserIdAsync("admin@demo.local");

        var (_, me) = await GetMeAsync(TestJwt.Create(userId));

        Assert.Equal(Roles.Admin, me!.Role);
        Assert.Equal(["Ankara", "Istanbul"], me.Fleets.Select(f => f.Name));
    }

    [Fact]
    public async Task Role_claim_in_the_token_is_ignored()
    {
        var userId = await api.GetUserIdAsync("viewer.ank@demo.local");

        // A token that claims Admin does not make a Viewer an Admin.
        var (_, me) = await GetMeAsync(TestJwt.Create(userId, roleClaim: Roles.Admin));

        Assert.Equal(Roles.Viewer, me!.Role);
        Assert.Equal(["Ankara"], me.Fleets.Select(f => f.Name));
    }

    [Fact]
    public async Task Removing_a_fleet_assignment_applies_to_the_next_request_with_the_same_token()
    {
        var user = await api.CreateUserAsync(Roles.Operator, "Istanbul");
        var token = TestJwt.Create(user.Id);
        Assert.Equal(["Istanbul"], (await GetMeAsync(token)).Body!.Fleets.Select(f => f.Name));

        await using (var scope = api.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.UserFleets.Where(uf => uf.UserId == user.Id).ExecuteDeleteAsync();
        }

        Assert.Empty((await GetMeAsync(token)).Body!.Fleets);
    }

    [Fact]
    public async Task Request_without_token_returns_401()
    {
        using var client = api.CreateClient();

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Expired_token_returns_401()
    {
        var userId = await api.GetUserIdAsync("admin@demo.local");

        var (status, _) = await GetMeAsync(TestJwt.Create(userId, lifetime: TimeSpan.FromMinutes(-5)));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Token_signed_with_another_key_returns_401()
    {
        var userId = await api.GetUserIdAsync("admin@demo.local");

        var (status, _) = await GetMeAsync(TestJwt.Create(userId, signingKey: "another-key-that-is-also-at-least-32-bytes"));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Valid_token_for_a_user_that_no_longer_exists_returns_401()
    {
        var (status, _) = await GetMeAsync(TestJwt.Create(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }
}
