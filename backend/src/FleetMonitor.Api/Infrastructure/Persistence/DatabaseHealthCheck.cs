using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FleetMonitor.Api.Infrastructure.Persistence;

// Reports Unhealthy (HTTP 503 on /api/health) when PostgreSQL cannot be reached.
public class DatabaseHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Cannot connect to the database.");
        }
        catch (Exception ex)
        {
            // The exception is logged by the health check middleware; the response body stays generic.
            return HealthCheckResult.Unhealthy("Cannot connect to the database.", ex);
        }
    }
}
