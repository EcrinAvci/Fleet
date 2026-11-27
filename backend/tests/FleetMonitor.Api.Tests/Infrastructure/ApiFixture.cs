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
    // The image declares VOLUME /var/lib/postgresql/data. A tmpfs mount there means Docker never creates
    // a volume for it: nothing is left behind even if Docker itself dies mid-run (taking Ryuk, which
    // normally removes containers and their volumes, with it). The data is throwaway anyway, and RAM is faster.
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17")
        .WithTmpfsMount("/var/lib/postgresql/data")
        .Build();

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

    // Client with a directly generated access token for the given (seeded or test) user.
    public async Task<HttpClient> ClientForAsync(string email) =>
        CreateClient().WithBearer(TestJwt.Create(await GetUserIdAsync(email)));

    public HttpClient ClientFor(AppUser user) => CreateClient().WithBearer(TestJwt.Create(user.Id));

    public async Task<Guid> GetFleetIdAsync(string name)
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Fleets.Where(f => f.Name == name).Select(f => f.Id).SingleAsync();
    }

    // A test-only vehicle (code TST-...) so tests can add telemetry/events without touching seed drones.
    public async Task<Guid> CreateVehicleAsync(string fleetName, Action<VehicleState>? configureState = null) =>
        (await CreateTestVehicleAsync(fleetName, configureState)).Id;

    public async Task<(Guid Id, string Code)> CreateTestVehicleAsync(string fleetName, Action<VehicleState>? configureState = null)
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var state = new VehicleState { Connectivity = Connectivity.Offline, UpdatedAt = DateTime.UtcNow };
        configureState?.Invoke(state);
        var vehicle = new Vehicle
        {
            Id = Guid.CreateVersion7(),
            Code = $"TST-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
            Name = "Test drone",
            Type = VehicleType.Drone,
            FleetId = await db.Fleets.Where(f => f.Name == fleetName).Select(f => f.Id).SingleAsync(),
            CreatedAt = DateTime.UtcNow,
            State = state,
        };
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return (vehicle.Id, vehicle.Code);
    }

    public async Task AddTelemetryAsync(Guid vehicleId, IEnumerable<DateTime> recordedAt)
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var seq = 0L;
        db.Telemetry.AddRange(recordedAt.Select(t => new Telemetry
        {
            VehicleId = vehicleId,
            Seq = ++seq,
            RecordedAt = t,
            ReceivedAt = t,
            Lat = 41.0,
            Lon = 29.0,
            AltitudeM = 100,
            BatteryPct = 80,
            SpeedMps = 10,
            HeadingDeg = 90,
            Status = VehicleStatus.Active,
        }));
        await db.SaveChangesAsync();
    }

    public async Task AddEventsAsync(Guid vehicleId, IEnumerable<DateTime> occurredAt)
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.VehicleEvents.AddRange(occurredAt.Select(t => new VehicleEvent
        {
            VehicleId = vehicleId,
            Type = VehicleEventType.StatusChanged,
            FromValue = nameof(VehicleStatus.Idle),
            ToValue = nameof(VehicleStatus.Active),
            OccurredAt = t,
            ReceivedAt = t,
        }));
        await db.SaveChangesAsync();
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
