using System.Text.Json.Serialization;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Modules.Access;
using FleetMonitor.Api.Modules.Auth;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// The connection string is read when the DbContext is resolved (not here at startup)
// so tests can override it through configuration.
builder.Services.AddDbContext<AppDbContext>((services, options) =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");
    options.UseNpgsql(connectionString)
        .UseSnakeCaseNamingConvention(); // LastSeenAt -> last_seen_at (EFCore.NamingConventions)
});

builder.Services.AddSingleton(TimeProvider.System);

// Enums travel as strings ("Active", "Offline"), never as numbers.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Errors are returned as RFC 7807 ProblemDetails. Stack traces only appear in Development
// (WebApplication enables the developer exception page there by default).
builder.Services.AddProblemDetails();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

// Modules
builder.Services.AddAccessModule();
builder.Services.AddAuthModule();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages(); // empty 4xx/5xx responses (e.g. 401 from JwtBearer) get a ProblemDetails body
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Healthy -> 200, Unhealthy -> 503.
app.MapHealthChecks("/api/health").AllowAnonymous();
app.MapAuthEndpoints();

await app.InitializeDatabaseAsync();
await app.RunAsync();

// Makes the implicit Program class visible to WebApplicationFactory<Program> in the tests.
public partial class Program;
