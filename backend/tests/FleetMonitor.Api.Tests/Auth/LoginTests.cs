using System.Net;
using System.Net.Http.Json;
using FleetMonitor.Api.Modules.Access;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace FleetMonitor.Api.Tests.Auth;

[Collection("Api")]
public class LoginTests(ApiFixture api)
{
    [Fact]
    public async Task Login_with_valid_credentials_returns_tokens_and_user()
    {
        using var client = api.CreateClient();

        var auth = await ApiFixture.LoginAsync(client, "operator.ist@demo.local");

        Assert.False(string.IsNullOrEmpty(auth.AccessToken));
        Assert.False(string.IsNullOrEmpty(auth.RefreshToken));
        Assert.Equal(15 * 60, auth.ExpiresIn);
        Assert.Equal("operator.ist@demo.local", auth.User.Email);
        Assert.Equal(Roles.Operator, auth.User.Role);
    }

    [Fact]
    public async Task Access_token_from_login_is_accepted_by_the_api()
    {
        using var client = api.CreateClient();
        var auth = await ApiFixture.LoginAsync(client, "viewer.ank@demo.local");

        var response = await client.WithBearer(auth.AccessToken).GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_with_wrong_password_returns_401_problem_details()
    {
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@demo.local", password = "wrong" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Unknown_email_gets_the_same_response_as_wrong_password()
    {
        using var client = api.CreateClient();

        var wrongPassword = await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@demo.local", password = "wrong" });
        var unknownEmail = await client.PostAsJsonAsync("/api/auth/login", new { email = "nobody@demo.local", password = "wrong" });

        Assert.Equal(wrongPassword.StatusCode, unknownEmail.StatusCode);
        Assert.Equal(
            (await wrongPassword.Content.ReadFromJsonAsync<ProblemDetails>())!.Title,
            (await unknownEmail.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);
    }

    [Fact]
    public async Task Missing_credentials_return_400()
    {
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Account_locks_after_5_failures_and_locked_login_looks_like_wrong_password()
    {
        var user = await api.CreateUserAsync(Roles.Viewer, "Ankara");
        using var client = api.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            var failed = await client.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = "wrong" });
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        // Correct password, but the account is now locked out.
        var locked = await client.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = "Demo123!" });

        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal("Invalid email or password.", (await locked.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);
    }
}
