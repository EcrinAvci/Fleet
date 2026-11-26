using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FleetMonitor.Api.Tests.Infrastructure;

// Boots the real API in memory against the given PostgreSQL database.
// Defaults: demo seed on, login rate limit effectively off (one test turns it back on).
public sealed class ApiFactory(
    string connectionString,
    IReadOnlyDictionary<string, string?>? overrides = null,
    Action<IServiceCollection>? configureServices = null)
    : WebApplicationFactory<Program>
{
    public const string SigningKey = "test-signing-key-that-is-at-least-32-bytes-long";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", connectionString);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("Seed:Enabled", "true");
        builder.UseSetting("LoginRateLimit:PermitLimit", "10000");
        builder.UseSetting("Mqtt:Enabled", "false"); // ingest tests call IngestHandler directly
        builder.UseSetting("Realtime:OfflineMonitorEnabled", "false"); // would flip other tests' vehicles to Offline

        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
            builder.UseSetting(key, value);

        // Runs after the app's own registrations, so replacements here win.
        if (configureServices is not null)
            builder.ConfigureTestServices(configureServices);
    }
}
