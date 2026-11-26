using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetMonitor.Api.Tests;

[Collection("Api")]
public class SeedTests(ApiFixture api)
{
    private static readonly string[] SeedEmails =
        ["admin@demo.local", "operator.ist@demo.local", "viewer.ank@demo.local", "operator.all@demo.local"];

    [Fact]
    public async Task Seeding_again_creates_no_duplicates()
    {
        // The fixture already seeded once at startup; run it twice more.
        for (var i = 0; i < 2; i++)
        {
            await using var scope = api.CreateScope();
            var services = scope.ServiceProvider;
            await SeedData.SeedDemoDataAsync(
                services.GetRequiredService<AppDbContext>(),
                services.GetRequiredService<UserManager<AppUser>>(),
                TimeProvider.System,
                CancellationToken.None);
        }

        await using var check = api.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await db.Fleets.CountAsync(f => f.Name == "Istanbul" || f.Name == "Ankara"));
        Assert.Equal(6, await db.Vehicles.CountAsync(v => v.Code.StartsWith("DRN-")));
        Assert.Equal(4, await db.Users.CountAsync(u => SeedEmails.Contains(u.Email!)));
        // admin 0 + operator.ist 1 + viewer.ank 1 + operator.all 2
        Assert.Equal(4, await db.UserFleets.CountAsync(uf => SeedEmails.Contains(uf.User!.Email!)));
        Assert.Equal(3, await db.Roles.CountAsync());
    }

    [Fact]
    public async Task Every_seeded_vehicle_has_an_offline_state_row()
    {
        await using var scope = api.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var states = await db.Vehicles.Where(v => v.Code.StartsWith("DRN-")).Select(v => v.State).ToListAsync();

        Assert.Equal(6, states.Count);
        Assert.All(states, s => Assert.Equal(Connectivity.Offline, s!.Connectivity));
    }
}
