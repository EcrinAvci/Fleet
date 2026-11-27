using System.Text.Json.Serialization;
using FleetMonitor.Api.Infrastructure.Http;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Modules.Access;
using FleetMonitor.Api.Modules.Admin;
using FleetMonitor.Api.Modules.Auth;
using FleetMonitor.Api.Modules.Ingest;
using FleetMonitor.Api.Modules.Realtime;
using FleetMonitor.Api.Modules.Vehicles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Console logs. Outside Development: one JSON object per line (built-in JSON formatter), with scopes,
// so log tooling can filter on TraceId (every HTTP request) and VehicleCode (every MQTT message, see
// MqttIngestService). Development keeps the readable text format. Set here rather than in appsettings
// so the choice cannot drift between environments.
if (builder.Environment.IsDevelopment())
{
    builder.Logging.AddSimpleConsole(o =>
    {
        o.IncludeScopes = true;
        o.TimestampFormat = "HH:mm:ss ";
        o.UseUtcTimestamp = true;
    });
}
else
{
    builder.Logging.AddJsonConsole(o =>
    {
        o.IncludeScopes = true;
        o.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
        o.UseUtcTimestamp = true;
    });
}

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
// The per-request traceId is removed from the body so that equal errors have byte-identical bodies
// (a 404 for an invisible vehicle must look exactly like one for a vehicle that does not exist).
// It is sent as the X-Trace-Id response header instead (TraceIdHeader).
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx => ctx.ProblemDetails.Extensions.Remove("traceId"));

// Built-in OpenAPI document at /openapi/v1.json (no Swagger UI).
builder.Services.AddOpenApi();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

// Modules
builder.Services.AddAccessModule();
builder.Services.AddAuthModule();
builder.Services.AddIngestModule();
builder.Services.AddRealtimeModule();

var app = builder.Build();

app.UseTraceIdHeader(); // first, so every response (including 500s) gets X-Trace-Id
app.UseExceptionHandler();
app.UseStatusCodePages(); // empty 4xx/5xx responses (e.g. 401 from JwtBearer) get a ProblemDetails body
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Healthy / Degraded (MQTT disconnected) -> 200, Unhealthy (database unreachable) -> 503.
app.MapHealthChecks("/api/health").AllowAnonymous();
app.MapOpenApi().AllowAnonymous(); // /openapi/v1.json: describes the API surface only, no data
app.MapAuthEndpoints();
app.MapVehiclesEndpoints();
app.MapAdminEndpoints();
app.MapRealtimeEndpoints();

// A startup failure must end the process with a non-zero exit code (restart policy, orchestrators),
// not leave an unhandled exception: as PID 1 in a container without an init process, the runtime's
// abort() is ignored by the kernel and the process spins at 100 % CPU instead of exiting.
// (docker-compose.yml also runs the API with `init: true` for any other unhandled exception.)
try
{
    // Configuration first (every option registered with ValidateOnStart): a bad or missing setting
    // fails with one clear line before the database is touched. The messages name the setting,
    // never its value.
    app.Services.GetRequiredService<IStartupValidator>().Validate();
}
catch (OptionsValidationException ex)
{
    app.Logger.LogCritical("Invalid configuration, exiting: {Errors}", string.Join(" ", ex.Failures));
    return 1;
}

try
{
    await app.InitializeDatabaseAsync();
}
catch (Exception ex)
{
    app.Logger.LogCritical(ex, "Database initialization failed; exiting");
    return 1;
}

await app.RunAsync();
return 0;

// Makes the implicit Program class visible to WebApplicationFactory<Program> in the tests.
public partial class Program;
