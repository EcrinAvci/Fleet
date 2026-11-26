using System.Net;
using FleetMonitor.Api.Tests.Infrastructure;

namespace FleetMonitor.Api.Tests;

[Collection("Api")]
public class HealthTests(ApiFixture api)
{
    [Fact]
    public async Task Health_returns_200_when_database_is_reachable()
    {
        using var client = api.CreateClient();

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Health_returns_503_when_database_is_unreachable()
    {
        // Port 1 on localhost: nothing listens there, so the connection fails fast.
        // Startup migrations are skipped, otherwise the app could not start at all.
        await using var factory = new ApiFactory(
            "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2",
            new Dictionary<string, string?> { ["Database:MigrateOnStartup"] = "false" });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
