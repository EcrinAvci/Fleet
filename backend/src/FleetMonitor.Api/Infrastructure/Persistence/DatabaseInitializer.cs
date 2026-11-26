using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FleetMonitor.Api.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    // Runs before the app starts serving: apply migrations, ensure roles, optionally seed demo data.
    // The database may not be up yet (after a Docker restart, depends_on is not applied), so transient
    // connection errors are retried with backoff for Database:StartupRetrySeconds (default 60).
    // If it still fails, the exception reaches Program.cs, which logs it and exits with code 1
    // so the container's restart policy takes over.
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        // Only switched off by the test that checks /api/health against an unreachable database.
        if (!app.Configuration.GetValue("Database:MigrateOnStartup", true))
            return;

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DatabaseInitializer));
        var window = TimeSpan.FromSeconds(app.Configuration.GetValue("Database:StartupRetrySeconds", 60));

        await RetryTransientAsync(
            () => InitializeOnceAsync(app, logger),
            window,
            app.Services.GetRequiredService<TimeProvider>(),
            logger,
            CancellationToken.None);
    }

    // Every step is idempotent (migrations are tracked, roles and seed only add what is missing),
    // so a failed attempt can simply be repeated with a fresh scope.
    private static async Task InitializeOnceAsync(WebApplication app, ILogger logger)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();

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

    // Retries `action` on transient database errors with exponential backoff (1, 2, 4, 8 s, then 10 s)
    // until `window` has passed. Non-transient errors (wrong password, a failing migration) are thrown
    // at once: waiting would not fix them. Waiting is Task.Delay, so the process is idle meanwhile.
    public static async Task RetryTransientAsync(
        Func<Task> action, TimeSpan window, TimeProvider clock, ILogger logger, CancellationToken ct)
    {
        var deadline = clock.GetUtcNow() + window;
        var delay = TimeSpan.FromSeconds(1);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await action();
                return;
            }
            catch (Exception ex) when (IsTransient(ex) && clock.GetUtcNow() + delay <= deadline)
            {
                logger.LogWarning("Database not reachable (attempt {Attempt}: {Error}); retrying in {Delay}s",
                    attempt, ex.Message, delay.TotalSeconds);
                await Task.Delay(delay, clock, ct);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 10));
            }
        }
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        NpgsqlException { IsTransient: true } => true,
        TimeoutException => true,
        { InnerException: { } inner } => IsTransient(inner),
        _ => false,
    };
}
