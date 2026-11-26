using System.Net;
using System.Net.Http.Json;
using FleetMonitor.Api.Tests.Infrastructure;

namespace FleetMonitor.Api.Tests.Auth;

[Collection("Api")]
public class LoginRateLimitTests(ApiFixture api)
{
    [Fact]
    public async Task Eleventh_login_within_a_minute_returns_429_with_retry_after()
    {
        // Own API instance with the production limit (10 per minute per IP) and a fresh limiter.
        await using var factory = new ApiFactory(api.ConnectionString, new Dictionary<string, string?>
        {
            ["LoginRateLimit:PermitLimit"] = "10",
            ["LoginRateLimit:WindowSeconds"] = "60",
        });
        using var client = factory.CreateClient();

        for (var i = 0; i < 10; i++)
        {
            var allowed = await client.PostAsJsonAsync("/api/auth/login", new { email = "nobody@demo.local", password = "x" });
            Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        var limited = await client.PostAsJsonAsync("/api/auth/login", new { email = "nobody@demo.local", password = "x" });

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
    }
}
