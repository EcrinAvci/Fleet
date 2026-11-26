using System.Net.Http.Json;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace FleetMonitor.Api.Tests.Infrastructure;

// One throwaway PostgreSQL container plus one API instance (migrated + seeded), shared by every
// test class in the "Api" collection. Tests in a collection run one after another.
// Requires a running Docker daemon.
public sealed class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => _postgres.GetConnectionString();

    public ApiFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        Factory = new ApiFactory(ConnectionString);
        Factory.CreateClient().Dispose(); // starts the app: migrations + seed
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    public HttpClient CreateClient() => Factory.CreateClient();

    public AsyncServiceScope CreateScope() => Factory.Services.CreateAsyncScope();

    // A fresh user per test keeps tests independent when they lock accounts or revoke tokens.
    // role null = a user without any role (password Demo123!).
    public async Task<AppUser> CreateUserAsync(string? role, params string[] fleetNames)
    {
        await using var scope = CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var email = $"{role?.ToLowerInvariant() ?? "norole"}-{Guid.NewGuid():N}@test.local";
        var user = new AppUser { Id = Guid.CreateVersion7(), UserName = email, Email = email, DisplayName = $"Test {role}" };
        Assert.True((await users.CreateAsync(user, SeedData.DemoPassword)).Succeeded);
        if (role is not null)
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);

        var fleetIds = await db.Fleets.Where(f => fleetNames.Contains(f.Name)).Select(f => f.Id).ToListAsync();
        db.UserFleets.AddRange(fleetIds.Select(id => new UserFleet { UserId = user.Id, FleetId = id }));
        await db.SaveChangesAsync();
        return user;
    }

    public async Task<Guid> GetUserIdAsync(string email)
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    public static async Task<AuthResponse> LoginAsync(HttpClient client, string email, string password = SeedData.DemoPassword)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }
}

[CollectionDefinition("Api")]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>;
