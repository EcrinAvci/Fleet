using FleetMonitor.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// The connection string is read when the DbContext is resolved (not here at startup)
// so tests can override it through configuration.
builder.Services.AddDbContext<AppDbContext>((services, options) =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");
    options.UseNpgsql(connectionString);
});

// Errors are returned as RFC 7807 ProblemDetails. Stack traces only appear in Development
// (WebApplication enables the developer exception page there by default).
builder.Services.AddProblemDetails();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Healthy -> 200, Unhealthy -> 503.
app.MapHealthChecks("/api/health");

app.Run();

// Makes the implicit Program class visible to WebApplicationFactory<Program> in the tests.
public partial class Program;
