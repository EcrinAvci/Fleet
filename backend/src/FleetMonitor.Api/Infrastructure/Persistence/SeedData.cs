using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Access;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FleetMonitor.Api.Infrastructure.Persistence;

// Idempotent: runs on every start. Creates only what is missing (by fleet name, vehicle code,
// user email) and never updates existing rows, so changes made through the admin API survive restarts.
public static class SeedData
{
    public const string DemoPassword = "Demo123!";

    // Reference data, ensured on every start even when the demo seed is disabled.
    public static async Task EnsureRolesAsync(RoleManager<IdentityRole<Guid>> roles)
    {
        foreach (var role in Roles.All)
        {
            if (await roles.RoleExistsAsync(role))
                continue;

            var result = await roles.CreateAsync(new IdentityRole<Guid>(role) { Id = Guid.CreateVersion7() });
            ThrowIfFailed(result, $"create role {role}");
        }
    }

    // Demo data (Seed__Enabled=true). Documented in the README.
    public static async Task SeedDemoDataAsync(AppDbContext db, UserManager<AppUser> users, TimeProvider clock, CancellationToken ct)
    {
        var istanbul = await EnsureFleetAsync(db, "Istanbul", ct);
        var ankara = await EnsureFleetAsync(db, "Ankara", ct);

        for (var i = 1; i <= 3; i++)
        {
            await EnsureVehicleAsync(db, clock, $"DRN-IST-{i:00}", $"Istanbul Drone {i}", istanbul.Id, ct);
            await EnsureVehicleAsync(db, clock, $"DRN-ANK-{i:00}", $"Ankara Drone {i}", ankara.Id, ct);
        }

        await EnsureUserAsync(db, users, "admin@demo.local", "Demo Admin", Roles.Admin, [], ct);
        await EnsureUserAsync(db, users, "operator.ist@demo.local", "Istanbul Operator", Roles.Operator, [istanbul.Id], ct);
        await EnsureUserAsync(db, users, "viewer.ank@demo.local", "Ankara Viewer", Roles.Viewer, [ankara.Id], ct);
        await EnsureUserAsync(db, users, "operator.all@demo.local", "All-fleets Operator", Roles.Operator, [istanbul.Id, ankara.Id], ct);
    }

    private static async Task<Fleet> EnsureFleetAsync(AppDbContext db, string name, CancellationToken ct)
    {
        var fleet = await db.Fleets.SingleOrDefaultAsync(f => f.Name == name, ct);
        if (fleet is not null)
            return fleet;

        fleet = new Fleet { Id = Guid.CreateVersion7(), Name = name };
        db.Fleets.Add(fleet);
        await db.SaveChangesAsync(ct);
        return fleet;
    }

    private static async Task EnsureVehicleAsync(AppDbContext db, TimeProvider clock, string code, string name, Guid fleetId, CancellationToken ct)
    {
        if (await db.Vehicles.AnyAsync(v => v.Code == code, ct))
            return;

        var now = clock.GetUtcNow().UtcDateTime;
        db.Vehicles.Add(new Vehicle
        {
            Id = Guid.CreateVersion7(),
            Code = code,
            Name = name,
            Type = VehicleType.Drone,
            FleetId = fleetId,
            CreatedAt = now,
            // Every vehicle has a state row from the start: Offline, no telemetry yet.
            State = new VehicleState { Connectivity = Connectivity.Offline, UpdatedAt = now },
        });
        await db.SaveChangesAsync(ct);
    }

    private static async Task EnsureUserAsync(
        AppDbContext db, UserManager<AppUser> users, string email, string displayName, string role, Guid[] fleetIds, CancellationToken ct)
    {
        if (await users.FindByEmailAsync(email) is not null)
            return;

        // One transaction so a crash cannot leave a user without its role or fleets
        // (the next run would skip it because the email already exists).
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var user = new AppUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = displayName,
        };
        ThrowIfFailed(await users.CreateAsync(user, DemoPassword), $"create user {email}");
        ThrowIfFailed(await users.AddToRoleAsync(user, role), $"add {email} to role {role}");

        foreach (var fleetId in fleetIds)
            db.UserFleets.Add(new UserFleet { UserId = user.Id, FleetId = fleetId });
        await db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);
    }

    private static void ThrowIfFailed(IdentityResult result, string action)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException($"Seed failed to {action}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
    }
}
