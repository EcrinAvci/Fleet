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
public class RefreshTokenTests(ApiFixture api)
{
    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

    [Fact]
    public async Task Refresh_rotates_the_token()
    {
        var user = await api.CreateUserAsync(Roles.Operator, "Istanbul");
        using var client = api.CreateClient();
        var login = await ApiFixture.LoginAsync(client, user.Email!);

        var response = await RefreshAsync(client, login.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var refreshed = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);
        Assert.False(string.IsNullOrEmpty(refreshed.AccessToken));

        // The new token works in turn.
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, refreshed.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Rotated_token_is_linked_to_its_replacement()
    {
        var user = await api.CreateUserAsync(Roles.Operator, "Istanbul");
        using var client = api.CreateClient();
        var login = await ApiFixture.LoginAsync(client, user.Email!);
        await RefreshAsync(client, login.RefreshToken);

        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = await db.RefreshTokens.SingleAsync(t => t.TokenHash == RefreshTokenService.Hash(login.RefreshToken));
        Assert.NotNull(old.RevokedAt);
        Assert.NotNull(old.ReplacedById);
    }

    [Fact]
    public async Task Reusing_a_rotated_token_revokes_all_of_the_users_tokens()
    {
        var user = await api.CreateUserAsync(Roles.Operator, "Istanbul");
        using var client = api.CreateClient();
        var sessionA = await ApiFixture.LoginAsync(client, user.Email!);
        var sessionB = await ApiFixture.LoginAsync(client, user.Email!); // e.g. a second device

        var rotatedA = (await (await RefreshAsync(client, sessionA.RefreshToken)).Content.ReadFromJsonAsync<AuthResponse>())!;

        // An attacker (or a buggy client) presents the already-rotated token.
        var reuse = await RefreshAsync(client, sessionA.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        // Every token of that user is now dead: the rotated one and the other session's.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, rotatedA.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, sessionB.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Two_concurrent_refreshes_with_the_same_token_succeed_at_most_once()
    {
        var user = await api.CreateUserAsync(Roles.Operator, "Istanbul");
        using var client = api.CreateClient();
        var login = await ApiFixture.LoginAsync(client, user.Email!);

        var responses = await Task.WhenAll(RefreshAsync(client, login.RefreshToken), RefreshAsync(client, login.RefreshToken));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Unknown_refresh_token_returns_401()
    {
        using var client = api.CreateClient();

        var response = await RefreshAsync(client, "not-a-real-token");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var user = await api.CreateUserAsync(Roles.Viewer, "Ankara");
        using var client = api.CreateClient();
        var login = await ApiFixture.LoginAsync(client, user.Email!);

        var logout = await client.WithBearer(login.AccessToken)
            .PostAsJsonAsync("/api/auth/logout", new { refreshToken = login.RefreshToken });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, login.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_requires_authentication()
    {
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = "x" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_tokens_are_stored_only_as_hashes()
    {
        var user = await api.CreateUserAsync(Roles.Viewer, "Ankara");
        using var client = api.CreateClient();
        var login = await ApiFixture.LoginAsync(client, user.Email!);

        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.RefreshTokens.Where(t => t.UserId == user.Id).Select(t => t.TokenHash).ToListAsync();

        Assert.DoesNotContain(login.RefreshToken, stored);
        Assert.Contains(RefreshTokenService.Hash(login.RefreshToken), stored);
    }
}
