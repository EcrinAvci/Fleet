using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FleetMonitor.Api.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    // Runs before the app starts serving: apply migrations, ensure roles, optionally seed demo data.
    // If the database is unreachable the API fails to start (compose restarts it).
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        // Only switched off by the test that checks /api/health against an unreachable database.
        if (!app.Configuration.GetValue("Database:MigrateOnStartup", true))
            return;

        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DatabaseInitializer));

        await db.Database.MigrateAsync();
        await SeedData.EnsureRolesAsync(services.GetRequiredService<RoleManager<IdentityRole<Guid>>>());

        if (app.Configuration.GetValue<bool>("Seed:Enabled"))
        {
            await SeedData.SeedDemoDataAsync(
                db,
                services.GetRequiredService<UserManager<AppUser>>(),
                services.GetRequiredService<TimeProvider>(),
                CancellationToken.None);
            logger.LogInformation("Demo seed data ensured (Seed:Enabled=true)");
        }
    }
}
